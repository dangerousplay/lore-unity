#nullable enable
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Lore.Unity.Agent
{
    public sealed class JsonRpcErrorObject
    {
        [JsonProperty("code")]
        public int Code { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; } = string.Empty;
    }

    public sealed class JsonRpcResponse<TResult>
    {
        [JsonProperty("jsonrpc")]
        public string JsonRpc { get; set; } = LoreJsonRpc.Version;

        [JsonProperty("id")]
        public object? Id { get; set; }

        [JsonProperty("result", NullValueHandling = NullValueHandling.Ignore)]
        public TResult? Result { get; set; }

        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
        public JsonRpcErrorObject? Error { get; set; }
    }

    public sealed class McpServerInfo
    {
        [JsonProperty("name")]
        public string Name { get; set; } = LoreJsonRpc.ServerName;

        [JsonProperty("version")]
        public string Version { get; set; } = LoreJsonRpc.ServerVersion;
    }

    public sealed class McpToolsCapability
    {
    }

    public sealed class McpCapabilities
    {
        [JsonProperty("tools")]
        public McpToolsCapability Tools { get; set; } = new McpToolsCapability();
    }

    public sealed class McpInitializeResult
    {
        [JsonProperty("protocolVersion")]
        public string ProtocolVersion { get; set; } = LoreJsonRpc.ProtocolVersion;

        [JsonProperty("capabilities")]
        public McpCapabilities Capabilities { get; set; } = new McpCapabilities();

        [JsonProperty("serverInfo")]
        public McpServerInfo ServerInfo { get; set; } = new McpServerInfo();
    }

    public sealed class McpEmptyResult
    {
    }

    public sealed class McpToolContentItem
    {
        [JsonProperty("type")]
        public string Type { get; set; } = LoreJsonRpc.ContentTypeText;

        [JsonProperty("text")]
        public string Text { get; set; } = string.Empty;
    }

    public sealed class McpToolCallResult
    {
        [JsonProperty("isError")]
        public bool IsError { get; set; }

        [JsonProperty("content")]
        public List<McpToolContentItem> Content { get; set; } = new List<McpToolContentItem>();
    }

    public sealed class McpToolsListResult
    {
        [JsonProperty("tools")]
        public object? Tools { get; set; }
    }

    public sealed class LoreBranchSwitchToolPayload
    {
        [JsonProperty("branch")]
        public string Branch { get; set; } = string.Empty;

        [JsonProperty("revision")]
        public string Revision { get; set; } = string.Empty;

        [JsonProperty("switchMessage")]
        public string SwitchMessage { get; set; } = string.Empty;

        [JsonProperty("avatarReload")]
        public LoreAvatarReloadReport? AvatarReload { get; set; }
    }
}
