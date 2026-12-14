using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Storage;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class InputSetTests
{
    private static AirElement Segment(int index, int count) => new()
    {
        Id = -1 - index, UniqueId = "duct-1", Kind = AirElementKind.Duct, SourceElementId = 1, SegmentIndex = index, SegmentCount = count
    };

    private static readonly AirElement Tee = new() { Id = 10, UniqueId = "tee-10", Kind = AirElementKind.Fitting, FittingKind = FittingKind.Tee };
    private static readonly AirElement Grille = new() { Id = 20, UniqueId = "grille-20", Kind = AirElementKind.Terminal };

    [Test]
    public void Key_ForSegment_UsesSourceDuct()
    {
        InputKey.For(Segment(1, 3), FlowMode.Pass).ShouldBe(new InputKey("duct-1", 1, 3, null));
        InputKey.For(Tee, FlowMode.Branch).ShouldBe(new InputKey("tee-10", 0, 0, FlowMode.Branch));
        InputKey.For(Grille, null).ShouldBe(new InputKey("grille-20", 0, 0, null));
    }

    [Test]
    public void RoundTrip_Json()
    {
        var set = new InputSet();
        set.Set(new InputKey("tee-10", 0, 0, FlowMode.Branch), new ManualInput(1.25, null, "Идельчик"));
        set.Set(new InputKey("duct-1", 2, 3, null), new ManualInput(null, 12.5, null));
        var json = InputSetJson.Write("П1", set);
        var (name, read) = InputSetJson.Read(json);
        name.ShouldBe("П1");
        read.Get(new InputKey("tee-10", 0, 0, FlowMode.Branch)).ShouldBe(new ManualInput(1.25, null, "Идельчик"));
        read.Get(new InputKey("duct-1", 2, 3, null)).ShouldBe(new ManualInput(null, 12.5, null));
        read.Keys.Count.ShouldBe(2);
        read.Changed.ShouldBeEmpty();
    }

    [Test]
    public void Read_Garbage_GivesEmptySet() => InputSetJson.Read("not json").Set.Keys.ShouldBeEmpty();

    [Test]
    public void Apply_SegmentCountChanged_DropsInputAndReports()
    {
        var set = new InputSet();
        set.Set(InputKey.For(Segment(1, 3), null), new ManualInput(null, 5, null));
        var dropped = new List<MissingDataItem>();
        set.Resolve(Segment(1, 2), null, dropped).ShouldBeNull();
        var item = dropped.ShouldHaveSingleItem();
        item.Kind.ShouldBe(MissingDataKind.SegmentInputDropped);
        item.ElementId.ShouldBe(1);
        item.Text.ShouldBe("Ручной ввод участка сброшен: воздуховод разбит иначе");
        set.Resolve(Segment(0, 2), null, dropped);
        dropped.Count.ShouldBe(1);
    }

    [Test]
    public void Apply_SameSplit_Applies()
    {
        var set = new InputSet();
        set.Set(InputKey.For(Segment(1, 3), null), new ManualInput(null, 5, null));
        set.Resolve(Segment(1, 3), null, []).ShouldBe(new ManualInput(null, 5, null));
    }

    [Test]
    public void TeeInput_PerMode()
    {
        var set = new InputSet();
        set.Set(InputKey.For(Tee, FlowMode.Branch), new ManualInput(2, null, null));
        set.Resolve(Tee, FlowMode.Pass, []).ShouldBeNull();
        set.Resolve(Tee, FlowMode.Branch, [])!.Zeta.ShouldBe(2);
    }

    [Test]
    public void Merge_OnlyChangedKeysOverwrite()
    {
        var stored = new InputSet();
        stored.Set(new InputKey("other", 0, 0, null), new ManualInput(1, null, null));
        stored.Set(new InputKey("grille-20", 0, 0, null), new ManualInput(3, null, null));
        stored.Set(new InputKey("gone", 0, 0, null), new ManualInput(4, null, null));
        var (_, fromModel) = InputSetJson.Read(InputSetJson.Write("П1", stored));

        var mine = InputSetJson.Read(InputSetJson.Write("П1", stored)).Set;
        mine.Set(new InputKey("grille-20", 0, 0, null), new ManualInput(null, 15, null));
        mine.Set(new InputKey("new", 0, 0, null), new ManualInput(7, null, null));
        mine.Set(new InputKey("gone", 0, 0, null), null);
        fromModel.Set(new InputKey("someone-else", 0, 0, null), new ManualInput(9, null, null));

        var merged = mine.MergeInto(fromModel);
        merged.Get(new InputKey("other", 0, 0, null))!.Zeta.ShouldBe(1);
        merged.Get(new InputKey("someone-else", 0, 0, null))!.Zeta.ShouldBe(9);
        merged.Get(new InputKey("grille-20", 0, 0, null))!.PressureLossPa.ShouldBe(15);
        merged.Get(new InputKey("new", 0, 0, null))!.Zeta.ShouldBe(7);
        merged.Get(new InputKey("gone", 0, 0, null)).ShouldBeNull();
    }

    [Test]
    public void EmptyInput_RemovesKey()
    {
        var set = new InputSet();
        var key = new InputKey("grille-20", 0, 0, null);
        set.Set(key, new ManualInput(1, null, null));
        set.Set(key, new ManualInput(null, null, null));
        set.Get(key).ShouldBeNull();
        set.Keys.ShouldBeEmpty();
        set.Changed.ShouldContain(key);
    }

    [Test]
    public void StorageName_HasNoRevitProhibitedCharacters()
    {
        var name = InputSetJson.StorageName("ПВ:1 {a}[b]|c;d<e>f?g`h~i\\j");
        name.ShouldStartWith("Аэродинамика - ");
        name.IndexOfAny(@":{}[]|;<>?`~\".ToCharArray()).ShouldBe(-1);
    }
}
