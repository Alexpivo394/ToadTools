using Collisions.Core;
using Collisions.ViewModels;
using Shouldly;
using ToadTools.Connection;

namespace ToadTools.Tests.Collisions;

/// <summary>Подставной Revit: открытый документ и переходы к коллизиям.</summary>
internal sealed class FakeRevit : IRevitBridge
{
    public (string? CentralPath, string FileName)? Document { get; set; } = ("RSN://srv/DON/DON_OV.rvt", "DON_OV.rvt");
    public List<NavigateRequest> Shown { get; } = [];
    public NavigateResult Result { get; set; } = new(true, OtherState.Selected, null);

    public Task<(string? CentralPath, string FileName)?> ActiveDocumentAsync() => Task.FromResult(Document);

    /// <summary>Переход не удался: Revit бросил это исключение.</summary>
    public Exception? Fail { get; set; }

    /// <summary>Переход идёт, пока тест не завершит эту задачу; null — сразу.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<NavigateResult> ShowAsync(NavigateRequest request)
    {
        Shown.Add(request);
        if (Gate is { } gate) await gate.Task;
        if (Fail is { } fail) throw fail;
        return Result;
    }

    public List<(NavigateRequest Request, CollisionElement Element)> Selected { get; } = [];
    public SelectState SelectResult { get; set; } = SelectState.Selected;

    public Task<SelectState> SelectAsync(NavigateRequest request, CollisionElement element)
    {
        Selected.Add((request, element));
        return Task.FromResult(SelectResult);
    }
}

public class PaneViewModelTests
{
    private static ModelMatch Match(string key, string path = "RSN://srv/DON/DON_OV.rvt") =>
        new(key, Guid.NewGuid(), "DON_OV.rvt", path, "ОВ", [new ModelPart(Guid.NewGuid(), "Часть 1", new DateTimeOffset(2026, 10, 30, 14, 5, 0, TimeSpan.Zero))]);

    private sealed record Setup(PaneViewModel Model, FakeClashApi Api, FakeRevit Revit, ConnectionStore Store, ModelChoices Choices, PaneSession Session,
        TempFolder Temp) : IDisposable
    {
        public FakeDialogs Dialogs { get; init; } = new();
        public PartMemory Parts { get; init; } = new(Temp.File("collisions.json"));
        public void Dispose() => Temp.Dispose();
    }

    private static Setup Create(bool connected = true, PaneSession? session = null, PartMemory? parts = null, bool compact = false)
    {
        var temp = new TempFolder();
        var store = new ConnectionStore(temp.File("toadflow.json"));
        if (connected) store.Save(new ToadFlowConnection("http://toadflow", "ivanov", "Иванов", "Designer", Guid.NewGuid(), "tf_x"));
        var api = new FakeClashApi();
        var revit = new FakeRevit();
        var choices = new ModelChoices(temp.File("models.json"));
        session ??= new PaneSession();
        var thumbnails = new ThumbnailCache(temp.File("images"), api.ImageAsync);
        var dialogs = new FakeDialogs();
        parts ??= new PartMemory(temp.File("collisions.json"));
        var model = new PaneViewModel(api, revit, store, choices, thumbnails, session, () => false, dialogs, parts, () => compact);
        return new Setup(model, api, revit, store, choices, session, temp) { Dialogs = dialogs, Parts = parts };
    }

    private static readonly Guid PartOne = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid PartTwo = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");

    /// <summary>Модель с двумя частями: строки по две на часть, фасет частей с числами.</summary>
    private static void TwoParts(Setup s, bool withFacet = true)
    {
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1, partId: PartOne), FakeClashApi.Row(2, partId: PartOne), FakeClashApi.Row(3, partId: PartTwo)];
        s.Api.Facets = new ModelFacets([], [], [], withFacet
            ? [new Facet(PartOne.ToString("D"), "Корпус 1", 2), new Facet(PartTwo.ToString("D"), "Корпус 2", 1)]
            : null);
    }

    [Test]
    public void Filters_Compact_CollapsedByDefault()
    {
        using var s = Create(compact: true);

        s.Model.FiltersExpanded.ShouldBeFalse();
    }

    [Test]
    public void Filters_Normal_ExpandedByDefault()
    {
        using var s = Create();

        s.Model.FiltersExpanded.ShouldBeTrue();
    }

    [Test]
    public async Task ActiveFilterCount_CountsNonDefault()
    {
        using var s = Create();
        TwoParts(s);
        await s.Model.ActivateAsync();
        (s.Model.ActiveFilterCount, s.Model.FiltersSummary).ShouldBe((0, "Фильтры"));

        s.Model.PartFilter = PartTwo.ToString("D");
        (s.Model.ActiveFilterCount, s.Model.FiltersSummary).ShouldBe((1, "Фильтры · 1 активный"));
        s.Model.PairFilter = "ОВ / КР";
        s.Model.LevelFilter = "Этаж 1";
        s.Model.StatusFilter = "fixed";
        s.Model.GroupFilter = "mine";
        (s.Model.ActiveFilterCount, s.Model.FiltersSummary).ShouldBe((5, "Фильтры · 5 активных"));

        // Поиск — вне сворачиваемого блока и в счёт не идёт.
        s.Model.StatusFilter = "open";
        s.Model.GroupFilter = "all";
        s.Model.Search = "123";
        (s.Model.ActiveFilterCount, s.Model.FiltersSummary).ShouldBe((3, "Фильтры · 3 активных"));
    }

    [Test]
    public void FiltersExpanded_RememberedInSession()
    {
        var session = new PaneSession();
        using (var first = Create(session: session, compact: true))
        {
            first.Model.FiltersExpanded = true;
        }

        using var second = Create(session: session, compact: true);

        second.Model.FiltersExpanded.ShouldBeTrue();
    }

    [Test]
    public void FiltersExpanded_NotToggled_FollowsSizeChange()
    {
        var compact = false;
        using var s = Create();
        var model = new PaneViewModel(s.Api, s.Revit, s.Store, s.Choices, new ThumbnailCache(s.Temp.File("img2"), s.Api.ImageAsync), new PaneSession(),
            () => false, s.Dialogs, s.Parts, () => compact);
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        model.FiltersExpanded.ShouldBeTrue();

        compact = true;
        model.SizeChanged();

        model.FiltersExpanded.ShouldBeFalse();
        raised.ShouldContain(nameof(PaneViewModel.FiltersExpanded));
    }

    [Test]
    public async Task Pane_OldServer_PartFilterHidden_ListLoads()
    {
        using var s = Create();
        TwoParts(s, withFacet: false);

        await s.Model.ActivateAsync();

        s.Model.ShowPartFilter.ShouldBeFalse();
        s.Model.PartOptions.ShouldBeEmpty();
        s.Model.Items.Count.ShouldBe(3);
        s.Model.Items.ShouldAllBe(i => i.PartName == null);
    }

    [Test]
    public async Task Pane_SinglePart_FilterHidden()
    {
        using var s = Create();
        TwoParts(s);
        s.Api.Facets = new ModelFacets([], [], [], [new Facet(PartOne.ToString("D"), "Корпус 1", 3)]);

        await s.Model.ActivateAsync();

        s.Model.ShowPartFilter.ShouldBeFalse();
        s.Model.Items.ShouldAllBe(i => i.PartName == null);
    }

    [Test]
    public async Task Pane_TwoParts_OptionsAllPlusEach()
    {
        using var s = Create();
        TwoParts(s);

        await s.Model.ActivateAsync();

        s.Model.ShowPartFilter.ShouldBeTrue();
        s.Model.PartOptions.Select(o => (o.Value, o.Label)).ToList().ShouldBe(
        [
            (null, "Все части (3)"), (PartOne.ToString("D"), "Корпус 1 (2)"), (PartTwo.ToString("D"), "Корпус 2 (1)")
        ]);
        s.Model.PartFilter.ShouldBeNull();
        s.Model.Items.ShouldAllBe(i => i.PartName == "Часть 1");
    }

    [Test]
    public async Task Pane_PartChosen_ReloadsFirstPageWithPart_HidesPartNames()
    {
        using var s = Create();
        TwoParts(s);
        await s.Model.ActivateAsync();

        s.Model.PartFilter = PartTwo.ToString("D");
        await s.Model.ApplyFiltersCommand.ExecuteAsync(null);

        var request = s.Api.PageRequests.Last();
        (request.Query.Part, request.Page).ShouldBe((PartTwo, 1));
        s.Model.Items.Select(i => i.Number).ShouldBe([3]);
        s.Model.Items.ShouldAllBe(i => i.PartName == null);
        s.Model.PartOptions.Count.ShouldBe(3);
    }

    [Test]
    public async Task Pane_PartChosen_RememberedForModel()
    {
        using var first = Create();
        TwoParts(first);
        await first.Model.ActivateAsync();
        first.Model.PartFilter = PartTwo.ToString("D");
        await first.Model.ApplyFiltersCommand.ExecuteAsync(null);

        using var second = Create(parts: new PartMemory(first.Temp.File("collisions.json")));
        TwoParts(second);
        await second.Model.ActivateAsync();

        second.Api.PageRequests.First().Query.Part.ShouldBe(PartTwo);
        second.Model.PartFilter.ShouldBe(PartTwo.ToString("D"));
        second.Model.Items.Select(i => i.Number).ShouldBe([3]);
    }

    [Test]
    public async Task Pane_AllPartsChosen_ForgetsRememberedPart()
    {
        using var s = Create();
        TwoParts(s);
        s.Parts.Set("k1", PartTwo);
        await s.Model.ActivateAsync();

        s.Model.PartFilter = null;
        await s.Model.ApplyFiltersCommand.ExecuteAsync(null);

        s.Api.PageRequests.Last().Query.Part.ShouldBeNull();
        s.Parts.Get("k1").ShouldBeNull();
    }

    [Test]
    public async Task Pane_RememberedPartGone_ResetToAll()
    {
        using var s = Create();
        TwoParts(s);
        s.Parts.Set("k1", Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000ff"));

        await s.Model.ActivateAsync();

        s.Api.PageRequests.Select(r => r.Query.Part).ToList().ShouldBe([Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000ff"), null]);
        s.Model.PartFilter.ShouldBeNull();
        s.Model.Items.Count.ShouldBe(3);
        s.Parts.Get("k1").ShouldBeNull();
    }

    [Test]
    public async Task Pane_PartChosen_HeaderShowsThatPartRun()
    {
        using var s = Create();
        var run = new DateTimeOffset(2026, 10, 30, 14, 5, 0, TimeSpan.Zero);
        var other = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
        s.Api.Resolve = (_, _) => new ModelResolve("path",
            [new ModelMatch("k1", Guid.NewGuid(), "DON_OV.rvt", "RSN://srv/DON/DON_OV.rvt", "ОВ",
                [new ModelPart(PartOne, "Корпус 1", run), new ModelPart(PartTwo, "Корпус 2", other)])]);
        s.Api.Rows = [FakeClashApi.Row(1, partId: PartOne), FakeClashApi.Row(3, partId: PartTwo)];
        s.Api.Facets = new ModelFacets([], [], [], [new Facet(PartOne.ToString("D"), "Корпус 1", 1), new Facet(PartTwo.ToString("D"), "Корпус 2", 1)]);
        await s.Model.ActivateAsync();
        s.Model.Parts.ShouldContain("Корпус 1");
        s.Model.Parts.ShouldContain("Корпус 2");

        s.Model.PartFilter = PartTwo.ToString("D");
        await s.Model.ApplyFiltersCommand.ExecuteAsync(null);

        s.Model.Parts.ShouldContain("Корпус 2");
        s.Model.Parts.ShouldNotContain("Корпус 1");
        s.Model.Parts.ShouldContain($"{other.ToLocalTime():dd.MM.yyyy HH:mm}");
    }

    [Test]
    public async Task Pane_NotConnected_Screen()
    {
        using var s = Create(connected: false);

        await s.Model.ActivateAsync();

        s.Model.Screen.ShouldBe(PaneScreen.NotConnected);
        s.Model.Message.ShouldBe("Войдите в ToadFlow, чтобы видеть коллизии");
        s.Api.PageRequests.ShouldBeEmpty();
    }

    [Test]
    public async Task Pane_NoDocument_Screen()
    {
        using var s = Create();
        s.Revit.Document = null;

        await s.Model.ActivateAsync();

        (s.Model.Screen, s.Model.Message).ShouldBe((PaneScreen.NoDocument, "Откройте модель проекта"));
    }

    [Test]
    public async Task Pane_NotFound_ShowsPath()
    {
        using var s = Create();
        string? askedPath = null, askedName = null;
        s.Api.Resolve = (path, name) =>
        {
            (askedPath, askedName) = (path, name);
            return new ModelResolve("none", []);
        };

        await s.Model.ActivateAsync();

        (askedPath, askedName).ShouldBe(("RSN://srv/DON/DON_OV.rvt", "DON_OV.rvt"));
        s.Model.Screen.ShouldBe(PaneScreen.NotFound);
        s.Model.Message.ShouldBe("Модель не участвует в проверках коллизий ToadFlow");
        s.Model.SearchedPath.ShouldBe("RSN://srv/DON/DON_OV.rvt");
    }

    [Test]
    public async Task Pane_TwoMatches_Choose_RemembersAndLoads()
    {
        using var s = Create();
        var (first, second) = (Match("k1"), Match("k2", @"\\fs\DON\DON_OV.rvt"));
        s.Api.Resolve = (_, _) => new ModelResolve("name", [first, second]);
        s.Api.Rows = [FakeClashApi.Row(1)];

        await s.Model.ActivateAsync();
        s.Model.Screen.ShouldBe(PaneScreen.Choose);
        s.Model.Message.ShouldBe("Таких моделей в ToadFlow несколько — выберите свою");
        s.Model.Matches.ShouldBe([first, second]);

        await s.Model.ChooseModelCommand.ExecuteAsync(second);

        s.Model.Screen.ShouldBe(PaneScreen.Ready);
        s.Api.PageRequests.ShouldHaveSingleItem().Key.ShouldBe("k2");
        s.Choices.Get("RSN://srv/DON/DON_OV.rvt").ShouldBe("k2");

        await s.Model.ActivateAsync(); // снова открыта та же модель — выбор помнится
        s.Model.Screen.ShouldBe(PaneScreen.Ready);
        s.Api.PageRequests.Last().Key.ShouldBe("k2");
    }

    [Test]
    public async Task Pane_AuthRequired_SwitchesToNotConnected()
    {
        using var s = Create();
        s.Api.Fail = new ToadFlowAuthRequiredException();

        await s.Model.ActivateAsync();

        s.Model.Screen.ShouldBe(PaneScreen.NotConnected);
        s.Model.Message.ShouldBe("Подключение к ToadFlow устарело — войдите заново");
        s.Store.Load().ShouldNotBeNull();
    }

    [Test]
    public async Task Pane_Unavailable_ShowsError()
    {
        using var s = Create();
        s.Api.Fail = new ToadFlowUnavailableException("Нет связи с ToadFlow: сервер не ответил за 15 с");

        await s.Model.ActivateAsync();

        (s.Model.Screen, s.Model.Message).ShouldBe((PaneScreen.Error, "Нет связи с ToadFlow: сервер не ответил за 15 с"));
    }

    [Test]
    public async Task Pane_Ready_VisitOncePerSession()
    {
        var session = new PaneSession();
        using var s = Create(session: session);
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);

        await s.Model.ActivateAsync();
        await s.Model.RefreshCommand.ExecuteAsync(null);
        await s.Model.ActivateAsync();

        s.Api.Visits.ShouldBe(1);
        s.Model.Header.ShouldBe("DON_OV.rvt · ОВ");
        s.Model.Parts.ShouldBe("Часть 1 — прогон " + new DateTimeOffset(2026, 10, 30, 14, 5, 0, TimeSpan.Zero).ToLocalTime().ToString("dd.MM.yyyy HH:mm"));
    }

    [Test]
    public async Task Pane_Groups_MineThenOther()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(2), FakeClashApi.Row(5), FakeClashApi.Row(1, mine: false)];
        (s.Api.Mine, s.Api.Other, s.Api.Fresh) = (2, 1, 3);

        await s.Model.ActivateAsync();

        s.Model.Items.Select(i => (i.Number, i.Group)).ShouldBe([(2, "Мои и общие"), (5, "Мои и общие"), (1, "Взяла другая сторона")]);
        (s.Model.MineCounter, s.Model.OtherCounter, s.Model.Counters).ShouldBe(("Мне править 2", "Другая сторона 1", "новых с прошлого захода 3"));
        var other = s.Model.Items[2];
        other.Own.ShouldBe("Воздуховоды · Воздуховод · 500x300 · 100001");
        other.Other.ShouldBe("DON_KR.rvt: Стены · Стена · 200 · 1");
        other.Taken.ShouldBe("взял(а) Петров");
        other.Status.ShouldBe("активная");
    }

    [Test]
    public async Task Pane_FilterChange_ReloadsFirstPage_RememberedInSession()
    {
        var session = new PaneSession();
        using var s = Create(session: session);
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        await s.Model.ActivateAsync();

        s.Model.Search = "ub-3";
        await s.Model.ApplyFiltersCommand.ExecuteAsync(null);

        s.Api.PageRequests.Last().Query.Search.ShouldBe("ub-3");
        session.QueryFor("k1").Search.ShouldBe("ub-3");
    }

    [Test]
    public async Task Pane_LoadMore_Appends()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = Enumerable.Range(1, 130).Select(i => FakeClashApi.Row(i)).ToList();

        await s.Model.ActivateAsync();
        s.Model.HasMore.ShouldBeTrue();
        await s.Model.LoadMoreCommand.ExecuteAsync(null);

        s.Model.Items.Count.ShouldBe(130);
        s.Model.HasMore.ShouldBeFalse();
    }

    [Test]
    public async Task Pane_ArrowDownOnLast_LoadsMore()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = Enumerable.Range(1, 130).Select(i => FakeClashApi.Row(i)).ToList();
        await s.Model.ActivateAsync();
        s.Model.SelectedItem = s.Model.Items[99];

        await s.Model.MoveAsync(1);

        s.Api.PageRequests.Last().Page.ShouldBe(2);
        s.Model.SelectedItem!.Number.ShouldBe(101);
        await s.Model.MoveAsync(-1);
        s.Model.SelectedItem!.Number.ShouldBe(100);
    }

    [Test]
    public async Task Pane_OpenItem_ShowsInRevitAndOpensCard()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        s.Revit.Result = new NavigateResult(true, OtherState.NoLink, null);
        await s.Model.ActivateAsync();

        await s.Model.OpenAsync(s.Model.Items[0]);

        var request = s.Revit.Shown.ShouldHaveSingleItem();
        request.ShouldBe(new NavigateRequest("ub-1", "DON_KR.rvt", "", "ua-1", (1000, 2000, 3000)));
        s.Model.Card.ShouldNotBeNull().Number.ShouldBe(1);
        s.Model.Card.NavigateMessage.ShouldBe("Модель DON_KR.rvt не подгружена связью");
        s.Api.MeRequests.ShouldBe(1);
    }

    [Test]
    public async Task Pane_CardChanged_RefreshesList()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);
        var before = s.Api.PageRequests.Count;

        await s.Model.Card!.TakeCommand.ExecuteAsync(null);

        s.Api.PageRequests.Count.ShouldBe(before + 1);
        s.Model.SelectedItem!.Number.ShouldBe(1);
    }

    [Test]
    public async Task Pane_SelectItem_ShowsInRevit()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();

        s.Model.SelectedItem = s.Model.Items[0];

        s.Revit.Shown.ShouldHaveSingleItem().OwnUniqueId.ShouldBe("ub-1");
        s.Model.Card.ShouldNotBeNull().Number.ShouldBe(1);
    }

    [Test]
    public async Task Pane_Open_MarksSeen()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1, unseen: true), FakeClashApi.Row(2, unseen: true)];
        await s.Model.ActivateAsync();
        s.Model.Items[0].Unseen.ShouldBeTrue();

        await s.Model.OpenAsync(s.Model.Items[0]);
        await s.Model.SeenTask;

        s.Api.Seen.ShouldBe([s.Api.Rows[0].Collision.Id]);
        s.Model.Items[0].Unseen.ShouldBeFalse();

        s.Api.SeenFail = new ToadFlowUnavailableException("нет сети");
        await s.Model.OpenAsync(s.Model.Items[1]);
        await s.Model.SeenTask;

        s.Model.Card.ShouldNotBeNull().Number.ShouldBe(2);
        s.Model.Screen.ShouldBe(PaneScreen.Ready);
        s.Model.Items[1].Unseen.ShouldBeTrue(); // сервер не отметил — точка вернулась
    }

    [Test]
    public async Task Pane_Open_DotOffBeforeServerAnswers()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1, unseen: true)];
        await s.Model.ActivateAsync();
        s.Api.SeenGate = new TaskCompletionSource();

        await s.Model.OpenAsync(s.Model.Items[0]);

        s.Model.Items[0].Unseen.ShouldBeFalse();
        s.Model.Items[0].Dot.ShouldBe("");
        s.Api.SeenGate.SetResult();
        await s.Model.SeenTask;
        s.Model.Items[0].Unseen.ShouldBeFalse();
    }

    [Test]
    public async Task Pane_Me_AskedAgainAfterReload()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);
        s.Model.Card!.CanTake.ShouldBeTrue();

        // вышел и вошёл другим пользователем — подключение сменилось, панель перезагружается
        s.Api.Me = new UserInfo(Guid.NewGuid(), "petrov", "Петров", Roles.Viewer, ["ОВ"]);
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);

        s.Api.MeRequests.ShouldBe(2);
        s.Model.Card!.CanTake.ShouldBeFalse();
    }

    [Test]
    public async Task Pane_UnexpectedError_ShowsError_NotStuck()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => throw new InvalidOperationException("сломалось");

        await s.Model.ActivateAsync();

        (s.Model.Screen, s.Model.Message).ShouldBe((PaneScreen.Error, "Непредвиденная ошибка: сломалось"));
        s.Model.IsBusy.ShouldBeFalse();
    }

    [Test]
    public async Task Pane_NotJsonAnswer_ShowsError()
    {
        using var s = Create();
        s.Api.Fail = new ToadFlowRequestException(200, "ToadFlow прислал непонятный ответ");

        await s.Model.ActivateAsync();

        (s.Model.Screen, s.Model.Message).ShouldBe((PaneScreen.Error, "ToadFlow прислал непонятный ответ"));
    }

    [Test]
    public async Task Pane_PasteId_AuthRequired_NotConnected()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("ov")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        s.Api.Card = _ => throw new ToadFlowAuthRequiredException();

        await s.Model.PasteAsync($"http://toadflow/clash/checks/1?collision={Guid.NewGuid()}");

        (s.Model.Screen, s.Model.Message).ShouldBe((PaneScreen.NotConnected, "Подключение к ToadFlow устарело — войдите заново"));
    }

    [Test]
    public async Task Pane_PasteNotReady_Hint()
    {
        using var s = Create();
        s.Revit.Document = null;
        await s.Model.ActivateAsync();

        await s.Model.PasteAsync("17");

        s.Model.Status.ShouldBe("Коллизию из буфера можно открыть, когда в панели показан список коллизий открытой модели");
    }

    [Test]
    public async Task Pane_RevitFails_CardSaysWhy()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        s.Revit.Fail = new InvalidOperationException("Модель открыта только для чтения");
        await s.Model.ActivateAsync();

        await s.Model.OpenAsync(s.Model.Items[0]);

        s.Model.Card.ShouldNotBeNull().NavigateMessage.ShouldBe("Не получилось показать коллизию в Revit: Модель открыта только для чтения");
    }

    [Test]
    public async Task Pane_HoldArrow_RevitGoesOnlyToLatestRow()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = Enumerable.Range(1, 5).Select(i => FakeClashApi.Row(i)).ToList();
        await s.Model.ActivateAsync();
        s.Revit.Gate = new TaskCompletionSource();

        var first = s.Model.OpenAsync(s.Model.Items[0]);
        var second = s.Model.OpenAsync(s.Model.Items[1]);
        var third = s.Model.OpenAsync(s.Model.Items[2]);
        s.Revit.Gate.SetResult();
        await Task.WhenAll(first, second, third);

        s.Revit.Shown.Select(r => r.OwnUniqueId).ShouldBe(["ub-1", "ub-3"]);
        s.Model.Card.ShouldNotBeNull().Number.ShouldBe(3);
        s.Model.Card.NavigateMessage.ShouldBeNull();
    }

    [Test]
    public async Task Pane_DocumentClosed_ClearsList()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);

        s.Model.DocumentClosed();

        (s.Model.Screen, s.Model.Message).ShouldBe((PaneScreen.NoDocument, "Откройте модель проекта"));
        s.Model.Items.ShouldBeEmpty();
        s.Model.Card.ShouldBeNull();
    }

    [Test]
    public async Task Pane_PasteNumber_SearchesAndSelects()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1), FakeClashApi.Row(17)];
        await s.Model.ActivateAsync();

        await s.Model.PasteAsync("ToadClash №17 — Часть 1");

        s.Api.PageRequests.Last().Query.Search.ShouldBe("17");
        s.Model.SelectedItem.ShouldNotBeNull().Number.ShouldBe(17);
        s.Model.Card.ShouldNotBeNull().Number.ShouldBe(17);
    }

    [Test]
    public async Task Pane_PasteIdOtherModel_StatusText()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("ov")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        var foreign = FakeClashApi.Row(7).Collision with { ModelB = "ar", ModelNameB = "DON_AR.rvt" };
        s.Api.Card = _ => new CollisionCardDto(foreign, []);
        await s.Model.ActivateAsync();
        var before = s.Api.PageRequests.Count;

        await s.Model.PasteAsync($"http://toadflow/clash/checks/{Guid.NewGuid()}?collision={foreign.Id}");

        s.Model.Status.ShouldBe("Коллизия №7 в моделях «DON_KR.rvt» и «DON_AR.rvt» — откройте одну из них");
        s.Api.PageRequests.Count.ShouldBe(before);
        s.Model.Card.ShouldBeNull();
    }

    [Test]
    public async Task Pane_PasteIdOpenModel_Selects()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("ov")]);
        s.Api.Rows = [FakeClashApi.Row(1), FakeClashApi.Row(9)];
        await s.Model.ActivateAsync();

        await s.Model.PasteAsync(s.Api.Rows[1].Collision.Id.ToString().Insert(0, "http://toadflow/clash/checks/1?collision="));

        s.Model.SelectedItem.ShouldNotBeNull().Number.ShouldBe(9);
        s.Model.Status.ShouldBe("");
    }

    [Test]
    public async Task Pane_NewForMeFilter()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1, unseen: true), FakeClashApi.Row(2)];
        (s.Api.Mine, s.Api.Other, s.Api.NewForMe) = (2, 0, 1);
        await s.Model.ActivateAsync();

        (s.Model.MineCounter, s.Model.OtherCounter, s.Model.Counters).ShouldBe(("Мне править 2", "Другая сторона 0", ""));
        s.Model.NewForMe.ShouldBe("Новые для меня 1");

        await s.Model.NewForMeFilterCommand.ExecuteAsync(null);

        s.Api.PageRequests.Last().Query.Since.ShouldBe("unseen");
        s.Model.Items.Select(i => i.Number).ShouldBe([1]);
        s.Model.NewForMeActive.ShouldBeTrue();

        await s.Model.NewForMeFilterCommand.ExecuteAsync(null);

        s.Api.PageRequests.Last().Query.Since.ShouldBeNull();
        s.Model.Items.Count.ShouldBe(2);
    }

    [Test]
    public async Task Pane_OldServer_NoNewForMe_FallsBack()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        (s.Api.Mine, s.Api.Other, s.Api.Fresh, s.Api.NewForMe) = (1, 0, 3, null);

        await s.Model.ActivateAsync();

        s.Model.Counters.ShouldBe("новых с прошлого захода 3");
        s.Model.NewForMe.ShouldBeNull();
    }

    [Test]
    public async Task Pane_ModelSwitched_CardCleared()
    {
        using var s = Create();
        var (ov, vk) = (Match("k-ov"), Match("k-vk", "RSN://srv/DON/DON_VK.rvt"));
        s.Api.Resolve = (path, _) => new ModelResolve("path", [path!.Contains("VK") ? vk : ov]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);
        s.Model.Card.ShouldNotBeNull();

        s.Revit.Document = ("RSN://srv/DON/DON_VK.rvt", "DON_VK.rvt");
        await s.Model.ActivateAsync();

        s.Model.Model!.Key.ShouldBe("k-vk");
        s.Model.Card.ShouldBeNull();
        s.Model.SelectedItem.ShouldBeNull();
    }

    [Test]
    public async Task Pane_ChooseModel_CardCleared()
    {
        using var s = Create();
        var (first, second) = (Match("k1"), Match("k2", @"\fsDONDON_OV.rvt"));
        s.Api.Resolve = (_, _) => new ModelResolve("name", [first]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);

        await s.Model.ChooseModelCommand.ExecuteAsync(second);

        s.Model.Card.ShouldBeNull();
    }

    [Test]
    public async Task Pane_SignedOut_CardCleared()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);

        s.Store.Clear();
        await s.Model.ActivateAsync();

        s.Model.Screen.ShouldBe(PaneScreen.NotConnected);
        s.Model.Card.ShouldBeNull();
    }

    [Test]
    public async Task Pane_ModelSwitched_PairLevelNotCarried()
    {
        var session = new PaneSession();
        using var s = Create(session: session);
        var (ov, vk) = (Match("k-ov"), Match("k-vk", "RSN://srv/DON/DON_VK.rvt"));
        s.Api.Resolve = (path, _) => new ModelResolve("path", [path!.Contains("VK") ? vk : ov]);
        await s.Model.ActivateAsync();
        (s.Model.StatusFilter, s.Model.PairFilter, s.Model.LevelFilter, s.Model.Search) = ("all", "АР × ОВ", "Этаж 3", "12");
        await s.Model.ApplyFiltersCommand.ExecuteAsync(null);

        s.Revit.Document = ("RSN://srv/DON/DON_VK.rvt", "DON_VK.rvt");
        await s.Model.ActivateAsync();

        var asked = s.Api.PageRequests.Last();
        (asked.Key, asked.Query.Status, asked.Query.Pair, asked.Query.Level, asked.Query.Search).ShouldBe(("k-vk", "all", null, null, null));
        (s.Model.PairFilter, s.Model.LevelFilter, s.Model.Search).ShouldBe((null, null, ""));

        s.Revit.Document = ("RSN://srv/DON/DON_OV.rvt", "DON_OV.rvt");
        await s.Model.ActivateAsync();

        asked = s.Api.PageRequests.Last();
        (asked.Key, asked.Query.Pair, asked.Query.Level, asked.Query.Search).ShouldBe(("k-ov", "АР × ОВ", "Этаж 3", "12"));
    }

    [Test]
    public async Task Pane_SignInAsOther_RightsOfNewUser()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        await s.Model.ActivateAsync();
        await s.Model.OpenAsync(s.Model.Items[0]);
        (s.Model.Card!.CanFixed, s.Model.Card.CanTake).ShouldBe((true, true));

        // на общем компьютере вышел проектировщик ОВ, вошёл проектировщик ВК
        s.Store.Clear();
        await s.Model.ActivateAsync();
        s.Store.Save(new ToadFlowConnection("http://toadflow", "sidorov", "Сидоров", "Designer", Guid.NewGuid(), "tf_y"));
        s.Api.Me = new UserInfo(Guid.NewGuid(), "sidorov", "Сидоров", Roles.Designer, ["ВК"]);
        await s.Model.ActivateAsync();
        s.Model.Card.ShouldBeNull();
        await s.Model.OpenAsync(s.Model.Items[0]);

        (s.Model.Card!.CanFixed, s.Model.Card.CanTake, s.Model.Card.CanNote).ShouldBe((false, false, true));
    }

    [Test]
    public async Task Counters_AreToggles_MineOtherNew()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1, unseen: true), FakeClashApi.Row(2, mine: false)];
        (s.Api.Mine, s.Api.Other, s.Api.NewForMe) = (1, 1, 1);
        await s.Model.ActivateAsync();
        (s.Model.MineCounter, s.Model.OtherCounter, s.Model.NewForMe).ShouldBe(("Мне править 1", "Другая сторона 1", "Новые для меня 1"));

        await s.Model.MineFilterCommand.ExecuteAsync(null);
        (s.Api.PageRequests.Last().Query.Group, s.Model.MineActive, s.Model.OtherActive).ShouldBe(("mine", true, false));

        await s.Model.OtherFilterCommand.ExecuteAsync(null);
        (s.Api.PageRequests.Last().Query.Group, s.Model.MineActive, s.Model.OtherActive).ShouldBe(("other", false, true));

        await s.Model.OtherFilterCommand.ExecuteAsync(null);
        (s.Api.PageRequests.Last().Query.Group, s.Model.OtherActive).ShouldBe(("all", false));

        await s.Model.NewForMeFilterCommand.ExecuteAsync(null);
        s.Api.PageRequests.Last().Query.Since.ShouldBe("unseen");
        s.Model.NewForMeActive.ShouldBeTrue();
    }

    [Test]
    public async Task Thumbnail_410_ShowsServerReason_NotDrawing()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        s.Api.ImageFail = new ToadFlowRequestException(410, "Выгрузка модели удалена — картинку не нарисовать");
        await s.Model.ActivateAsync();
        var item = s.Model.Items[0];
        item.ThumbnailText.ShouldBe(CollisionItemViewModel.Drawing);

        _ = item.Image; // строка показалась на экране — картинка запрошена
        await WaitUntil(() => item.ThumbnailFailed);

        item.ThumbnailText.ShouldBe("Выгрузка модели удалена — картинку не нарисовать");
    }

    [Test]
    public async Task Thumbnail_NoServerText_SaysNoImage()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];
        s.Api.ImageFail = new ToadFlowRequestException(500, "ToadFlow ответил 500") { FromServer = false };
        await s.Model.ActivateAsync();
        var item = s.Model.Items[0];

        _ = item.Image;
        await WaitUntil(() => item.ThumbnailFailed);

        item.ThumbnailText.ShouldBe(ThumbnailResult.NoImage);
    }

    private static async Task WaitUntil(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        done().ShouldBeTrue();
    }
    /// <summary>Сервер ToadFlow 3.7+: фасеты проверок, моделей и категорий.</summary>
    private static void NewServer(Setup s)
    {
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1), FakeClashApi.Row(2)];
        s.Api.Facets = new ModelFacets([], [], [], null, [new Facet("c1", "АР × ОВ", 2)], [new Facet("DON_KR.rvt", "DON_KR.rvt", 2)],
            [new Facet("OST_Walls", "OST_Walls", 2)]);
    }

    [Test]
    public async Task NewFilters_HiddenWithoutFacets()
    {
        using var s = Create();
        s.Api.Resolve = (_, _) => new ModelResolve("path", [Match("k1")]);
        s.Api.Rows = [FakeClashApi.Row(1)];

        await s.Model.ActivateAsync();

        s.Model.ShowExtraFilters.ShouldBeFalse();
        s.Api.PageRequests.Last().Query.ShouldBe(new CollisionQuery());
    }

    [Test]
    public async Task NewFilters_SentToServer()
    {
        using var s = Create();
        NewServer(s);
        await s.Model.ActivateAsync();
        s.Model.ShowExtraFilters.ShouldBeTrue();
        s.Model.CategoryOptions.Select(o => o.Label).ShouldContain(l => l.StartsWith("Стены"));

        s.Model.CheckFilter = "c1";
        s.Model.ModelFilter = "DON_KR.rvt";
        s.Model.CategoryFilter = "OST_Walls";
        await s.Model.StuckFilterCommand.ExecuteAsync(null);

        var query = s.Api.PageRequests.Last().Query;
        (query.Check, query.Model, query.Category, query.StuckDays).ShouldBe(("c1", "DON_KR.rvt", "OST_Walls", 14));
        s.Model.ActiveFilterCount.ShouldBe(3);
    }

    [Test]
    public async Task GroupBy_SetPairOnlyWithCheck()
    {
        using var s = Create();
        NewServer(s);
        await s.Model.ActivateAsync();
        s.Model.GroupByOptions.Select(o => o.Value).ShouldNotContain("setpair");

        s.Model.CheckFilter = "c1";
        s.Model.GroupByOptions.Select(o => o.Value).ShouldContain("setpair");
        s.Model.GroupByFilter = "setpair";
        s.Model.CheckFilter = null;

        s.Model.GroupByFilter.ShouldBeNull();
        s.Api.PageRequests.Last().Query.GroupBy.ShouldBeNull();
    }

    [Test]
    public async Task GroupBy_RowsGroupedByLabelWithCount()
    {
        using var s = Create();
        NewServer(s);
        s.Api.Rows = [FakeClashApi.Row(1) with { GroupKey = "c1", GroupLabel = "АР × ОВ" }, FakeClashApi.Row(2, mine: false) with { GroupKey = "c1", GroupLabel = "АР × ОВ" }];
        s.Api.Groups = [new CollisionGroup("c1", "АР × ОВ", 2)];

        await s.Model.ActivateAsync();
        s.Model.GroupByFilter = "check";
        await Task.Yield();

        s.Api.PageRequests.Last().Query.GroupBy.ShouldBe("check");
        s.Model.Items.Select(i => i.Group).Distinct().ShouldBe(["АР × ОВ (2)"]);
    }

    [Test]
    public async Task FilterMemory_RoundTripBetweenRuns()
    {
        using var temp = new TempFolder();
        var memory = new FilterMemory(temp.File("filters.json"));
        new PaneSession(memory).Remember("k1", new CollisionQuery("fixed", "mine", "АР × ОВ", "Этаж 1", "123", "unseen", null, "c1", "DON_KR.rvt", "OST_Walls", 14, "level"));

        var query = new PaneSession(memory).QueryFor("k1");

        query.ShouldBe(new CollisionQuery("fixed", "mine", "АР × ОВ", "Этаж 1", null, null, null, "c1", "DON_KR.rvt", "OST_Walls", 14, "level"));
    }

    [Test]
    public async Task FilterMemory_StaleCheck_Reset()
    {
        using var temp = new TempFolder();
        var memory = new FilterMemory(temp.File("filters.json"));
        new PaneSession(memory).Remember("k1", new CollisionQuery(Check: "gone", GroupBy: "setpair"));
        using var s = Create(session: new PaneSession(memory));
        NewServer(s);

        await s.Model.ActivateAsync();

        (s.Model.CheckFilter, s.Model.GroupByFilter).ShouldBe((null, null));
        var last = s.Api.PageRequests.Last().Query;
        (last.Check, last.GroupBy).ShouldBe((null, null));
        new PaneSession(memory).QueryFor("k1").Check.ShouldBeNull();
    }
}
