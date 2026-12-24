#nullable enable
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lore.Unity.Agent;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Opt-in loopback-only (127.0.0.1) HTTP MCP JSON-RPC 2.0 server inside Unity Editor.
    /// Disabled by default; supports optional Bearer token auth and dispatches cleanly through LoreAgentCommandRouter.
    /// </summary>
    [InitializeOnLoad]
    public static class LoreMcpBridge
    {
        private static HttpListener? _listener;
        private static CancellationTokenSource? _cts;
        private static LoreNativeClient? _client;

        public static bool IsRunning => _listener != null && _listener.IsListening;
        public static string EndpointUrl => $"http://127.0.0.1:{LoreEditorSettings.Current.mcpPort}/mcp/";

        static LoreMcpBridge()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;

            if (LoreEditorSettings.Current.enableMcpBridge)
            {
                EditorApplication.delayCall += Start;
            }
        }

        public static void Start()
        {
            if (IsRunning) return;

            var settings = LoreEditorSettings.Current;
            var port = Math.Clamp(settings.mcpPort, 1024, 65535);
            var prefix = $"http://127.0.0.1:{port}/mcp/";

            try
            {
                _client = new LoreNativeClient();
                var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                var shelf = new LoreShelfService(Path.Combine(projectRoot, "UserSettings", "LoreShelves"));
                var router = new LoreAgentCommandRouter(
                    _client,
                    LoreEditorSettings.ResolveRepositoryRoot,
                    AvatarReloadService.Instance,
                    shelf);

                var manifestPath = Path.Combine(projectRoot, "Packages", "com.lore.unity", "tools", "mcp-tools.json");
                var manifestJson = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : "{\"tools\":[]}";
                var handler = new LoreMcpJsonRpcHandler(router, manifestJson);

                _cts = new CancellationTokenSource();
                _listener = new HttpListener();
                _listener.Prefixes.Add(prefix);
                _listener.Start();

                Debug.Log($"[Lore MCP] Listening on {prefix}");
                _ = Task.Run(() => AcceptLoopAsync(_listener, handler, settings.mcpBearerToken, _cts.Token));
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Lore MCP] Failed to start loopback bridge on {prefix}: {ex.Message}");
                Stop();
            }
        }

        public static void Stop()
        {
            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
                _cts = null;

                if (_listener != null)
                {
                    if (_listener.IsListening) _listener.Stop();
                    _listener.Close();
                    _listener = null;
                }

                _client?.Dispose();
                _client = null;
            }
            catch
            {
                // Ignore shutdown exceptions during Unity domain reload.
            }
        }

        private static async Task AcceptLoopAsync(
            HttpListener listener,
            LoreMcpJsonRpcHandler handler,
            string? bearerToken,
            CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (!string.Equals(ctx.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.Response.StatusCode = 405;
                            ctx.Response.Close();
                            return;
                        }

                        if (!string.IsNullOrEmpty(bearerToken))
                        {
                            var auth = ctx.Request.Headers["Authorization"];
                            if (!string.Equals(auth, "Bearer " + bearerToken, StringComparison.Ordinal))
                            {
                                ctx.Response.StatusCode = 401;
                                ctx.Response.Close();
                                return;
                            }
                        }

                        string body;
                        using (var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8))
                        {
                            body = await reader.ReadToEndAsync().ConfigureAwait(false);
                        }

                        var responseJson = await handler.HandleRequestAsync(body, ct).ConfigureAwait(false);
                        var bytes = Encoding.UTF8.GetBytes(responseJson);
                        ctx.Response.ContentType = "application/json; charset=utf-8";
                        ctx.Response.ContentLength64 = bytes.Length;
                        ctx.Response.StatusCode = 200;
                        await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
                        ctx.Response.Close();
                    }
                    catch
                    {
                        try
                        {
                            ctx.Response.StatusCode = 500;
                            ctx.Response.Close();
                        }
                        catch
                        {
                            // Ignore closed stream.
                        }
                    }
                }, ct);
            }
        }
    }
}
