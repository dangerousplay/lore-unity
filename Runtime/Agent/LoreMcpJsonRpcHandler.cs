#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Lore.Unity.Agent
{
    /// <summary>
    /// Engine-independent MCP JSON-RPC 2.0 protocol handler using Newtonsoft.Json (Unity 2022.3 native),
    /// typed DTOs, and LoreJsonRpc constants.
    /// </summary>
    public sealed class LoreMcpJsonRpcHandler
    {
        private readonly LoreAgentCommandRouter _router;
        private readonly string _toolsManifestJson;

        public LoreMcpJsonRpcHandler(LoreAgentCommandRouter router, string? toolsManifestJson = null)
        {
            _router = router ?? throw new ArgumentNullException(nameof(router));
            _toolsManifestJson = string.IsNullOrWhiteSpace(toolsManifestJson)
                ? "{\"tools\":[]}"
                : toolsManifestJson!;
        }

        public async Task<string> HandleRequestAsync(string requestJson, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(requestJson))
            {
                return BuildError(null, LoreJsonRpc.ParseError, "Empty JSON-RPC request.");
            }

            try
            {
                var token = JToken.Parse(requestJson);
                if (token is not JObject root)
                {
                    return BuildError(null, LoreJsonRpc.InvalidRequest, "JSON-RPC request must be an object.");
                }

                object? id = null;
                var idToken = root["id"];
                if (idToken != null)
                {
                    id = idToken.Type switch
                    {
                        JTokenType.Integer => idToken.Value<long>(),
                        JTokenType.Float => idToken.Value<double>(),
                        JTokenType.String => idToken.Value<string>(),
                        _ => null
                    };
                }

                var methodToken = root["method"];
                if (methodToken == null || methodToken.Type != JTokenType.String)
                {
                    return BuildError(id, LoreJsonRpc.InvalidRequest, "Missing 'method' string.");
                }

                var method = methodToken.Value<string>() ?? string.Empty;
                switch (method)
                {
                    case LoreJsonRpc.MethodInitialize:
                        return JsonConvert.SerializeObject(new JsonRpcResponse<McpInitializeResult>
                        {
                            Id = id,
                            Result = new McpInitializeResult()
                        });

                    case LoreJsonRpc.MethodNotificationsInitialized:
                        return JsonConvert.SerializeObject(new JsonRpcResponse<McpEmptyResult>
                        {
                            Id = id,
                            Result = new McpEmptyResult()
                        });

                    case LoreJsonRpc.MethodToolsList:
                    {
                        var manifest = JObject.Parse(_toolsManifestJson);
                        var tools = manifest["tools"] ?? new JArray();
                        return JsonConvert.SerializeObject(new JsonRpcResponse<McpToolsListResult>
                        {
                            Id = id,
                            Result = new McpToolsListResult { Tools = tools }
                        });
                    }

                    case LoreJsonRpc.MethodToolsCall:
                    {
                        if (root["params"] is not JObject paramsObj)
                        {
                            return BuildError(id, LoreJsonRpc.InvalidParams, "Missing 'params' object for tools/call.");
                        }

                        var nameToken = paramsObj["name"];
                        if (nameToken == null || nameToken.Type != JTokenType.String)
                        {
                            return BuildError(id, LoreJsonRpc.InvalidParams, "Missing tool 'name' for tools/call.");
                        }

                        var toolName = nameToken.Value<string>() ?? string.Empty;
                        var argsJson = paramsObj["arguments"]?.ToString(Formatting.None) ?? "{}";

                        var resp = await _router.DispatchAsync(toolName, argsJson, cancellationToken).ConfigureAwait(false);
                        var payloadText = JsonConvert.SerializeObject(resp);

                        return JsonConvert.SerializeObject(new JsonRpcResponse<McpToolCallResult>
                        {
                            Id = id,
                            Result = new McpToolCallResult
                            {
                                IsError = !resp.Ok,
                                Content = new List<McpToolContentItem>
                                {
                                    new McpToolContentItem { Text = payloadText }
                                }
                            }
                        });
                    }

                    default:
                        return BuildError(id, LoreJsonRpc.MethodNotFound, $"Method not found: '{method}'.");
                }
            }
            catch (JsonException ex)
            {
                return BuildError(null, LoreJsonRpc.ParseError, $"Parse error: {ex.Message}");
            }
            catch (Exception ex)
            {
                return BuildError(null, LoreJsonRpc.InternalError, $"Internal error: {ex.Message}");
            }
        }

        private static string BuildError(object? id, int code, string message)
        {
            return JsonConvert.SerializeObject(new JsonRpcResponse<object>
            {
                Id = id,
                Error = new JsonRpcErrorObject { Code = code, Message = message }
            });
        }
    }
}
