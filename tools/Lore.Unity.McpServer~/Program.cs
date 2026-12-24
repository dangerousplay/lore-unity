using System.ComponentModel;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

var endpoint = Environment.GetEnvironmentVariable("LORE_UNITY_MCP_URL") ?? "http://127.0.0.1:8765/mcp/";
var token = Environment.GetEnvironmentVariable("LORE_UNITY_MCP_TOKEN");

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddConsole(opts => opts.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton(new UnityBridgeClient(endpoint, token));
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<LoreUnityMcpTools>();

await builder.Build().RunAsync();

public sealed class UnityBridgeClient
{
    private readonly HttpClient _http = new();
    private readonly string _endpoint;
    private int _nextId;

    public UnityBridgeClient(string endpoint, string? bearerToken)
    {
        _endpoint = endpoint;
        if (!string.IsNullOrEmpty(bearerToken))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }
    }

    public async Task<string> CallToolAsync(string name, object arguments, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            method = "tools/call",
            @params = new { name, arguments }
        });

        using var resp = await _http.PostAsync(
            _endpoint,
            new StringContent(payload, Encoding.UTF8, "application/json"),
            ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }
}

[McpServerToolType]
public sealed class LoreUnityMcpTools(UnityBridgeClient bridge)
{
    [McpServerTool(Name = "lore_status"), Description("Get current Lore repository status, branch, revision, and changed files from Unity.")]
    public Task<string> Status(bool scan = false, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_status", new { scan }, ct);

    [McpServerTool(Name = "lore_diff"), Description("Get pre-commit or revision diff for a Unity asset path.")]
    public Task<string> Diff(string path, string? sourceRevision = null, string? targetRevision = null, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_diff", new { path, sourceRevision, targetRevision }, ct);

    [McpServerTool(Name = "lore_file_history"), Description("List modification history for a specific Unity asset path.")]
    public Task<string> FileHistory(string path, string? branch = null, int limit = 50, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_file_history", new { path, branch, limit }, ct);

    [McpServerTool(Name = "lore_branch_list"), Description("List Lore branches and identify the active branch.")]
    public Task<string> BranchList(CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_branch_list", new { }, ct);

    [McpServerTool(Name = "lore_branch_switch_and_reload"), Description("Safely switch Lore branches and reload the active VRChat avatar in Unity.")]
    public Task<string> BranchSwitchAndReload(string branch, string? revision = null, bool reset = false, bool confirmReset = false, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_branch_switch_and_reload", new { branch, revision, reset, confirmReset }, ct);

    [McpServerTool(Name = "lore_commit"), Description("Commit staged changes as a checkpoint.")]
    public Task<string> Commit(string message, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_commit", new { message }, ct);

    [McpServerTool(Name = "lore_push"), Description("Push/upload branch checkpoints to the configured Lore remote.")]
    public Task<string> Push(string? branch = null, bool fastForwardMerge = false, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_push", new { branch, fastForwardMerge }, ct);

    [McpServerTool(Name = "lore_shelf_save"), Description("Save current uncommitted changes into a local shelf outside Assets/.")]
    public Task<string> ShelfSave(string label = "Work in Progress", CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_shelf_save", new { label }, ct);

    [McpServerTool(Name = "lore_shelf_list"), Description("List saved uncommitted-change shelves.")]
    public Task<string> ShelfList(CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_shelf_list", new { }, ct);

    [McpServerTool(Name = "lore_shelf_apply"), Description("Apply a saved shelf onto the active working tree.")]
    public Task<string> ShelfApply(string shelfId, CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_shelf_apply", new { shelfId }, ct);

    [McpServerTool(Name = "lore_avatar_reload"), Description("Reload the active/pinned VRChat avatar prefab instance in Unity.")]
    public Task<string> AvatarReload(CancellationToken ct = default) =>
        bridge.CallToolAsync("lore_avatar_reload", new { }, ct);
}
