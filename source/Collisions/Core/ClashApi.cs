using ToadTools.Connection;

namespace Collisions.Core;

/// <summary>Маршруты ToadFlow, которые нужны плагину «Коллизии». Интерфейс — для тестов моделей представления.</summary>
public interface IClashApi
{
    Task<ModelResolve> ResolveAsync(string? path, string? name, CancellationToken ct);
    Task<ModelCollisionPage> CollisionsAsync(string key, CollisionQuery query, int page, CancellationToken ct);
    Task<UserInfo> MeAsync(CancellationToken ct);
    Task<CollisionCardDto> CardAsync(Guid id, CancellationToken ct);
    Task<byte[]> ImageAsync(Guid id, string version, CancellationToken ct);
    Task VisitAsync(CancellationToken ct);

    /// <summary>Отметка «я открыл коллизию»: она перестаёт быть новой для меня.</summary>
    Task SeenAsync(Guid id, CancellationToken ct);
    Task TakeAsync(Guid id, CancellationToken ct);
    Task PassAsync(Guid id, string assignee, string? note, CancellationToken ct);
    Task SetStatusAsync(Guid id, string status, string? note, CancellationToken ct);
    Task NoteAsync(Guid id, string text, CancellationToken ct);

    /// <summary>Массовое действие над коллизиями одной части: права и переходы — как поштучно, отказ по одной не мешает остальным.</summary>
    /// <param name="action"><c>Take</c>, <c>Assignee</c>, <c>Fake</c>, <c>FixedPending</c>, <c>Note</c>.</param>
    /// <param name="assignee">Для <c>Assignee</c>: <c>SideA</c>, <c>SideB</c>, <c>Both</c>.</param>
    Task<BulkResult> BulkAsync(Guid partId, string action, IReadOnlyList<Guid> ids, string? note, string? assignee, CancellationToken ct);

    string ViewerUrl(Guid partId, Guid collisionId);
}

/// <summary>Клиент коллизий ToadFlow поверх общего подключения ToadTools.</summary>
public sealed class ClashApi(ToadFlowClient client) : IClashApi
{
    public const int PageSize = 100;

    private static string E(string value) => Uri.EscapeDataString(value);

    public Task<ModelResolve> ResolveAsync(string? path, string? name, CancellationToken ct) =>
        client.GetAsync<ModelResolve>($"/api/clash/models/resolve?path={E(path ?? "")}&name={E(name ?? "")}", ct);

    public Task<ModelCollisionPage> CollisionsAsync(string key, CollisionQuery query, int page, CancellationToken ct)
    {
        var parts = new List<string> { $"status={E(query.Status)}", $"group={E(query.Group)}" };
        if (!string.IsNullOrWhiteSpace(query.Pair)) parts.Add($"pair={E(query.Pair!)}");
        if (!string.IsNullOrWhiteSpace(query.Level)) parts.Add($"level={E(query.Level!)}");
        if (!string.IsNullOrWhiteSpace(query.Search)) parts.Add($"q={E(query.Search!.Trim())}");
        if (!string.IsNullOrWhiteSpace(query.Since)) parts.Add($"since={E(query.Since!)}");
        if (query.Part is { } part) parts.Add($"part={part:D}");
        if (!string.IsNullOrWhiteSpace(query.Check)) parts.Add($"check={E(query.Check!)}");
        if (!string.IsNullOrWhiteSpace(query.Model)) parts.Add($"model={E(query.Model!)}");
        if (!string.IsNullOrWhiteSpace(query.Category)) parts.Add($"category={E(query.Category!)}");
        if (query.StuckDays is > 0) parts.Add($"stuckDays={query.StuckDays}");
        if (!string.IsNullOrWhiteSpace(query.GroupBy)) parts.Add($"groupBy={E(query.GroupBy!)}");
        parts.Add($"page={page}");
        parts.Add($"pageSize={PageSize}");
        return client.GetAsync<ModelCollisionPage>($"/api/clash/models/{E(key)}/collisions?{string.Join("&", parts)}", ct);
    }

    public Task<UserInfo> MeAsync(CancellationToken ct) => client.MeAsync(ct);

    public Task<CollisionCardDto> CardAsync(Guid id, CancellationToken ct) => client.GetAsync<CollisionCardDto>($"/api/clash/collisions/{id}", ct);

    public Task<byte[]> ImageAsync(Guid id, string version, CancellationToken ct) => client.GetBytesAsync($"/api/clash/collisions/{id}/image?v={E(version)}", ct);

    public Task VisitAsync(CancellationToken ct) => client.PostAsync<object>("/api/clash/my/visit", null, ct);

    public Task SeenAsync(Guid id, CancellationToken ct) => client.PostAsync<object>($"/api/clash/collisions/{id}/seen", null, ct);

    public Task TakeAsync(Guid id, CancellationToken ct) => client.PostAsync<object>($"/api/clash/collisions/{id}/take", null, ct);

    public Task PassAsync(Guid id, string assignee, string? note, CancellationToken ct) =>
        client.PostAsync<object>($"/api/clash/collisions/{id}/assignee", new { assignee, note }, ct);

    public Task SetStatusAsync(Guid id, string status, string? note, CancellationToken ct) =>
        client.PostAsync<object>($"/api/clash/collisions/{id}/status", new { status, note }, ct);

    public Task NoteAsync(Guid id, string text, CancellationToken ct) => client.PostAsync<object>($"/api/clash/collisions/{id}/notes", new { text }, ct);

    public async Task<BulkResult> BulkAsync(Guid partId, string action, IReadOnlyList<Guid> ids, string? note, string? assignee, CancellationToken ct) =>
        await client.PostAsync<BulkResult>("/api/clash/collisions/bulk", new { partId, action, note, assignee, ids }, ct)
        ?? throw new InvalidOperationException("ToadFlow не ответил, что изменилось");

    public string ViewerUrl(Guid partId, Guid collisionId) => client.WebUrl($"/clash/checks/{partId}?collision={collisionId}") ?? "";
}
