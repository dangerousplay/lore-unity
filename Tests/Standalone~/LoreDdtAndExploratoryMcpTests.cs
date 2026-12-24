#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lore.Unity;
using Lore.Unity.Agent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Lore.Unity.Tests
{
    public sealed class PathNormalizationCase
    {
        public string Input { get; set; } = string.Empty;
        public string Expected { get; set; } = string.Empty;
        public bool IsBinary { get; set; }
    }

    public sealed class McpRpcCase
    {
        public string Name { get; set; } = string.Empty;
        public string RequestJson { get; set; } = string.Empty;
        public bool ExpectError { get; set; }
        public int ExpectedErrorCode { get; set; }
    }

    public sealed class LoreDdtAndExploratoryMcpTests
    {
        public static IEnumerable<object[]> PathCases()
        {
            var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "path-normalization-cases.json"));
            var items = JsonConvert.DeserializeObject<List<PathNormalizationCase>>(json) ?? new List<PathNormalizationCase>();
            foreach (var item in items)
            {
                yield return new object[] { item.Input, item.Expected, item.IsBinary };
            }
        }

        public static IEnumerable<object[]> McpRpcCases()
        {
            var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mcp-rpc-cases.json"));
            var items = JsonConvert.DeserializeObject<List<McpRpcCase>>(json) ?? new List<McpRpcCase>();
            foreach (var item in items)
            {
                yield return new object[] { item.Name, item.RequestJson, item.ExpectError, item.ExpectedErrorCode };
            }
        }

        [Theory]
        [MemberData(nameof(PathCases))]
        public void DDT_PathNormalizationAndBinaryClassification(string input, string expected, bool expectedBinary)
        {
            var normalized = LorePathUtils.NormalizeRepoRelativePath(input);
            Assert.Equal(expected, normalized);
            Assert.Equal(expectedBinary, LorePathUtils.IsLikelyBinaryExtension(normalized));
        }

        [Theory]
        [MemberData(nameof(McpRpcCases))]
        public async Task DDT_McpJsonRpcHandler_ReturnsTypedResponses(
            string caseName,
            string requestJson,
            bool expectError,
            int expectedErrorCode)
        {
            Assert.False(string.IsNullOrEmpty(caseName));
            var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mcp-tools.json"));
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo", new FakeAvatarHost());
            var handler = new LoreMcpJsonRpcHandler(router, manifest);

            var raw = await handler.HandleRequestAsync(requestJson);
            var parsed = JsonConvert.DeserializeObject<JsonRpcResponse<JToken>>(raw);
            Assert.NotNull(parsed);
            Assert.Equal(LoreJsonRpc.Version, parsed!.JsonRpc);

            if (expectError)
            {
                Assert.NotNull(parsed.Error);
                Assert.Equal(expectedErrorCode, parsed.Error!.Code);
            }
            else
            {
                Assert.Null(parsed.Error);
            }
        }

        [Fact]
        public async Task Exploratory_LiveLoopbackMcpServer_EndToEndWithRealLorelib()
        {
            const string token = "exploratory-secret-token";
            var port = GetFreeLoopbackPort();
            var prefix = $"http://127.0.0.1:{port}/mcp/";
            var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mcp-tools.json"));

            var tempRoot = Path.Combine(Path.GetTempPath(), "lore_mcp_e2e_" + Guid.NewGuid().ToString("N"));
            var repoDir = Path.Combine(tempRoot, "repo");
            var shelfDir = Path.Combine(tempRoot, "shelves");
            Directory.CreateDirectory(repoDir);

            using var client = new LoreNativeClient(offline: true);
            Assert.True(client.IsNativeAvailable, client.AvailabilityDiagnostic);

            var createRes = await client.CreateRepositoryAsync(repoDir, "Exploratory MCP VRChat Repo");
            Assert.True(createRes.Success, createRes.ErrorMessage);

            var matPath = Path.Combine(repoDir, "Assets", "Materials", "Hair.mat");
            var texPath = Path.Combine(repoDir, "Assets", "Textures", "Hair.png");
            Directory.CreateDirectory(Path.GetDirectoryName(matPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(texPath)!);
            await File.WriteAllTextAsync(matPath, "color: white\nshininess: 0.2\n");
            await File.WriteAllBytesAsync(texPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01 });

            var shelf = new LoreShelfService(shelfDir);
            var avatarHost = new FakeAvatarHost();
            var router = new LoreAgentCommandRouter(client, () => repoDir, avatarHost, shelf);
            var handler = new LoreMcpJsonRpcHandler(router, manifest);

            using var cts = new CancellationTokenSource();
            using var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();

            var serverTask = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested && listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }

                    if (!string.Equals(ctx.Request.HttpMethod, LoreJsonRpc.HttpPost, StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
                        ctx.Response.Close();
                        continue;
                    }

                    var auth = ctx.Request.Headers[LoreJsonRpc.AuthorizationHeader];
                    if (!string.Equals(auth, LoreJsonRpc.BearerPrefix + token, StringComparison.Ordinal))
                    {
                        ctx.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                        ctx.Response.Close();
                        continue;
                    }

                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    var body = await reader.ReadToEndAsync();
                    var respJson = await handler.HandleRequestAsync(body, cts.Token);
                    var bytes = Encoding.UTF8.GetBytes(respJson);
                    ctx.Response.ContentType = LoreJsonRpc.HttpContentTypeJson;
                    ctx.Response.ContentLength64 = bytes.Length;
                    ctx.Response.StatusCode = (int)HttpStatusCode.OK;
                    await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                    ctx.Response.Close();
                }
            });

            try
            {
                using var http = new HttpClient();

                // 1. Auth guard (401)
                var unauthResp = await http.PostAsync(prefix, new StringContent("{}", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

                // 2. Method guard (405)
                var getResp = await http.GetAsync(prefix);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, getResp.StatusCode);

                // 3. MCP initialize
                var initJson = await CallRpcAsync(http, prefix, new { jsonrpc = LoreJsonRpc.Version, id = 1, method = LoreJsonRpc.MethodInitialize });
                var init = JsonConvert.DeserializeObject<JsonRpcResponse<McpInitializeResult>>(initJson)!;
                Assert.Equal(LoreJsonRpc.ServerName, init.Result!.ServerInfo.Name);
                Assert.Equal(LoreJsonRpc.ProtocolVersion, init.Result.ProtocolVersion);

                // 4. MCP tools/list matches manifest count
                var listJson = await CallRpcAsync(http, prefix, new { jsonrpc = LoreJsonRpc.Version, id = 2, method = LoreJsonRpc.MethodToolsList });
                var listObj = JObject.Parse(listJson);
                var toolsArray = (JArray)listObj["result"]!["tools"]!;
                Assert.True(toolsArray.Count >= 15);

                // 5. Status -> Stage -> Commit
                var statusResp = await CallToolTypedAsync<LoreStatusResult>(http, prefix, 3, LoreToolNames.Status, new { scan = true });
                Assert.True(statusResp.Ok);
                Assert.True(statusResp.Data!.Entries.Count >= 2);

                var stageResp = await CallToolTypedAsync<LoreOperationResult>(http, prefix, 4, LoreToolNames.Stage, new { paths = new[] { "Assets/Materials/Hair.mat", "Assets/Textures/Hair.png" } });
                Assert.True(stageResp.Ok);

                var commitResp = await CallToolTypedAsync<LoreOperationResult>(http, prefix, 5, LoreToolNames.Commit, new { message = "Exploratory checkpoint" });
                Assert.True(commitResp.Ok);

                // 6. Edit material -> pre-commit diff
                await File.WriteAllTextAsync(matPath, "color: cyan\nshininess: 0.95\n");
                var diffResp = await CallToolTypedAsync<LoreDiffResult>(http, prefix, 6, LoreToolNames.Diff, new { path = "Assets/Materials/Hair.mat" });
                Assert.True(diffResp.Ok);
                Assert.Contains("cyan", diffResp.Data!.RawUnifiedDiff);

                // 7. Shelf save -> overwrite -> shelf apply restores WIP
                var shelfSaved = await CallToolTypedAsync<LoreShelfManifest>(http, prefix, 7, LoreToolNames.ShelfSave, new { label = "Cyan Hair WIP" });
                Assert.True(shelfSaved.Ok);
                await File.WriteAllTextAsync(matPath, "color: black\n");
                var shelfApplied = await CallToolTypedAsync<LoreOperationResult>(http, prefix, 8, LoreToolNames.ShelfApply, new { shelfId = shelfSaved.Data!.Id });
                Assert.True(shelfApplied.Ok);
                Assert.Contains("cyan", await File.ReadAllTextAsync(matPath));

                // 8. Asset history via real lore_file_history FFI
                var fileHist = await CallToolTypedAsync<List<LoreAssetHistoryEntry>>(http, prefix, 9, LoreToolNames.FileHistory, new { path = "Assets/Materials/Hair.mat" });
                Assert.True(fileHist.Ok);
                Assert.NotEmpty(fileHist.Data!);

                // 9. Destructive branch reset rejected without confirmReset
                var guardResp = await CallToolTypedAsync<JToken>(http, prefix, 10, LoreToolNames.BranchSwitchAndReload, new { branch = "main", reset = true });
                Assert.False(guardResp.Ok);
                Assert.Equal(LoreErrorCodes.ResetConfirmationRequired, guardResp.ErrorCode);

                // 10. Offline push fails gracefully with structured error
                var pushResp = await CallToolTypedAsync<JToken>(http, prefix, 11, LoreToolNames.Push, new { branch = statusResp.Data.Branch });
                Assert.False(pushResp.Ok);
            }
            finally
            {
                cts.Cancel();
                if (listener.IsListening) listener.Stop();
                try { await serverTask; } catch { }
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        private sealed class TypedAgentEnvelope<T>
        {
            public bool Ok { get; set; }
            public T? Data { get; set; }
            public string? ErrorCode { get; set; }
            public string? ErrorMessage { get; set; }
        }

        private static async Task<TypedAgentEnvelope<T>> CallToolTypedAsync<T>(
            HttpClient http,
            string url,
            int id,
            string toolName,
            object arguments)
        {
            var raw = await CallRpcAsync(http, url, new
            {
                jsonrpc = LoreJsonRpc.Version,
                id,
                method = LoreJsonRpc.MethodToolsCall,
                @params = new { name = toolName, arguments }
            });
            var rpc = JsonConvert.DeserializeObject<JsonRpcResponse<McpToolCallResult>>(raw)!;
            Assert.Null(rpc.Error);
            var text = rpc.Result!.Content[0].Text;
            var env = JsonConvert.DeserializeObject<TypedAgentEnvelope<T>>(text)!;
            Assert.Equal(!env.Ok, rpc.Result.IsError);
            return env;
        }

        private static async Task<string> CallRpcAsync(HttpClient http, string url, object payload)
        {
            var json = JsonConvert.SerializeObject(payload);
            var resp = await http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            return await resp.Content.ReadAsStringAsync();
        }

        private static int GetFreeLoopbackPort()
        {
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            tcp.Stop();
            return port;
        }
    }
}
