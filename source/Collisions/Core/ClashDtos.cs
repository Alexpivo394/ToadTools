namespace Collisions.Core;

/// <summary>Статус коллизии, как его отдаёт ToadFlow (строкой). <c>Unknown</c> — статус сервера новее плагина.</summary>
public enum CollisionStatus
{
    New,
    Active,
    Returned,
    Fake,
    FixedPending,
    Fixed,
    GoneByRules,
    Unchecked,
    Unknown
}

/// <summary>Кто правит коллизию. <c>Unknown</c> — значение сервера новее плагина.</summary>
public enum CollisionAssignee
{
    Both,
    SideA,
    SideB,
    Unknown
}

public sealed record ModelPart(Guid Id, string Name, DateTimeOffset? LastApprovedRunAt);

/// <param name="Key">Ключ модели в коллизиях: по нему спрашивается список.</param>
public sealed record ModelMatch(string Key, Guid Id, string Name, string ModelPath, string? Discipline, IReadOnlyList<ModelPart> Parts);

/// <param name="By"><c>path</c>, <c>name</c> или <c>none</c>.</param>
public sealed record ModelResolve(string By, IReadOnlyList<ModelMatch> Matches);

/// <summary>Коллизия, как строка списков ToadFlow.</summary>
public sealed record CollisionRowDto(
    Guid Id,
    int Number,
    CollisionStatus Status,
    CollisionAssignee Assignee,
    bool FoundNow,
    float DepthMm,
    double X,
    double Y,
    double Z,
    string ModelA,
    string ModelNameA,
    string UniqueIdA,
    long ElementIdA,
    string DisciplineA,
    string CategoryA,
    string? FamilyA,
    string? TypeA,
    string? LevelA,
    string ModelB,
    string ModelNameB,
    string UniqueIdB,
    long ElementIdB,
    string DisciplineB,
    string CategoryB,
    string? FamilyB,
    string? TypeB,
    string? LevelB,
    IReadOnlyList<string> Checks,
    int FirstVersion,
    int LastFoundVersion,
    Guid? SuggestedPredecessorId,
    int? SuggestedPredecessorNumber,
    string ImageVersion);

/// <summary>Элемент одной стороны коллизии.</summary>
public sealed record CollisionSide(string ModelKey, string ModelName, string UniqueId, long ElementId, string Discipline, string Category, string? Family,
    string? Type, string? Level)
{
    /// <summary>«Категория · семейство · тип · ID»; категория по-русски, как в вебе.</summary>
    public string Title =>
        string.Join(" · ", new[] { CategoryNames.Label(Category), Family, Type, ElementId.ToString() }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <param name="Side">Сторона открытой модели: <c>A</c>, <c>B</c> или <c>AB</c>.</param>
/// <param name="MineToFix">Правит сторона открытой модели или обе.</param>
public sealed record ModelCollisionRow(
    CollisionRowDto Collision,
    Guid PartId,
    string PartName,
    string Side,
    bool MineToFix,
    string? TakenBy,
    DateTimeOffset? TakenAt,
    bool Unseen = false,
    string? GroupKey = null,
    string? GroupLabel = null)
{
    public CollisionSide A => new(Collision.ModelA, Collision.ModelNameA, Collision.UniqueIdA, Collision.ElementIdA, Collision.DisciplineA,
        Collision.CategoryA, Collision.FamilyA, Collision.TypeA, Collision.LevelA);

    public CollisionSide B => new(Collision.ModelB, Collision.ModelNameB, Collision.UniqueIdB, Collision.ElementIdB, Collision.DisciplineB,
        Collision.CategoryB, Collision.FamilyB, Collision.TypeB, Collision.LevelB);

    /// <summary>Свой элемент: из открытой модели (при <c>AB</c> — сторона A).</summary>
    public CollisionSide Own => Side == "B" ? B : A;

    /// <summary>Второй элемент: из другой модели (при <c>AB</c> — сторона B той же модели).</summary>
    public CollisionSide Other => Side == "B" ? A : B;
}

public sealed record Facet(string Value, string Label, int Count);

/// <param name="Parts">Части здания с числами; null — сервер до ToadFlow 3.5.0 без этого фасета.</param>
/// <param name="Checks">Проверки («группа A × группа B»); null — сервер до ToadFlow 3.7.0: фильтров проверки, модели, категории и группировки нет.</param>
/// <param name="Models">Модели другой стороны по имени.</param>
/// <param name="Categories">Категории элементов.</param>
public sealed record ModelFacets(IReadOnlyList<Facet> Pairs, IReadOnlyList<Facet> Levels, IReadOnlyList<Facet> Statuses, IReadOnlyList<Facet>? Parts = null,
    IReadOnlyList<Facet>? Checks = null, IReadOnlyList<Facet>? Models = null, IReadOnlyList<Facet>? Categories = null);

/// <summary>Группа строк списка: ключ, подпись, число коллизий.</summary>
public sealed record CollisionGroup(string Key, string Label, int Count);

/// <param name="NewSinceVisit">Открытые коллизии модели, найденные или вернувшиеся после прошлого захода; без учёта фильтров.</param>
/// <param name="NewForMe">Открытые, которые пользователь не открывал с их появления или возврата; null — сервер до ToadClash 1.0.0 без этого поля.</param>
/// <param name="Groups">С группировкой (<see cref="CollisionQuery.GroupBy" />): группы в порядке строк; null — без группировки или старый сервер.</param>
public sealed record ModelCollisionPage(int Total, int Mine, int Other, IReadOnlyList<ModelCollisionRow> Items, ModelFacets Facets, int NewSinceVisit = 0,
    int? NewForMe = null, IReadOnlyList<CollisionGroup>? Groups = null);

/// <summary>Запись ленты коллизии.</summary>
public sealed record FeedEntryDto(
    DateTimeOffset At,
    string Kind,
    string? UserName,
    string Text,
    CollisionStatus? FromStatus,
    CollisionStatus? ToStatus,
    int? Version,
    float? DepthMm,
    Guid? UserId);

public sealed record CollisionCardDto(CollisionRowDto Collision, IReadOnlyList<FeedEntryDto> Feed);

/// <param name="Status"><c>open</c>, <c>fake</c>, <c>fixed</c>, <c>all</c>.</param>
/// <param name="Group"><c>mine</c>, <c>other</c>, <c>all</c>.</param>
/// <param name="Level">Ключ уровня; <c>-</c> — без уровня.</param>
/// <param name="Search">№, ID элемента или UniqueId.</param>
/// <param name="Since"><c>unseen</c> — только новые для меня.</param>
/// <param name="Part">Часть здания; null — все части.</param>
/// <param name="Check">Ключ проверки.</param>
/// <param name="Model">Имя модели другой стороны.</param>
/// <param name="Category">Категория элемента любой из сторон.</param>
/// <param name="StuckDays">Только висящие: открытые без движения столько дней.</param>
/// <param name="GroupBy">Группировка строк: <c>check</c>, <c>setpair</c> (с <see cref="Check" />), <c>pair</c>, <c>level</c>, <c>model</c>; null — по «кто правит».</param>
public sealed record CollisionQuery(string Status = "open", string Group = "all", string? Pair = null, string? Level = null, string? Search = null,
    string? Since = null, Guid? Part = null, string? Check = null, string? Model = null, string? Category = null, int? StuckDays = null,
    string? GroupBy = null);

/// <summary>Коллизия, которую массовое действие не изменило, и почему — тот же текст, что у поштучного отказа.</summary>
public sealed record BulkRefusal(int Number, string Reason);

/// <summary>Итог массового действия <c>/api/clash/collisions/bulk</c>.</summary>
/// <param name="Unchanged">Уже были такими, как просили: не изменены, но и не отказ.</param>
public sealed record BulkResult(int Done, IReadOnlyList<BulkRefusal> Refused, int Unchanged = 0);
