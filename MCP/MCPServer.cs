using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LMSView;

/// Model Context Protocol 서버 (stdio, 줄 단위 JSON-RPC 2.0).
/// `LMSView.exe --mcp` 로 실행되며, 앱이 저장한 토큰(SecretStore)으로 LMS 에 접근한다.
public static class MCPServer
{
    /// 앱 버전과 같다 (csproj 의 &lt;Version&gt;)
    public static string ServerVersion => AppInfo.Version;
    private static readonly object OutputLock = new();
    private static StreamWriter? _out;

    private static readonly JsonSerializerOptions WireOptions = Json.NodeOptions(false);

    public static void Run()
    {
        var utf8 = new UTF8Encoding(false);
        _out = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        try { Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true }); } catch { }
        Log("LMS View MCP 서버 시작 (stdio)");

        using var reader = new StreamReader(Console.OpenStandardInput(), utf8);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(trimmed); }
            catch
            {
                Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = null, ["error"] = new JsonObject { ["code"] = -32700, ["message"] = "Parse error" } });
                continue;
            }
            if (node is JsonArray batch)
            {
                foreach (var m in batch) if (m is JsonObject o) Handle(o);
            }
            else if (node is JsonObject message)
            {
                Handle(message);
            }
        }
        // 클라이언트가 stdin 을 닫으면 종료
        Environment.Exit(0);
    }

    public static void Log(string message)
    {
        try { Console.Error.WriteLine("[learningx-mcp] " + message); } catch { }
    }

    private static void Send(JsonObject message)
    {
        var text = message.ToJsonString(WireOptions);
        lock (OutputLock)
        {
            _out?.WriteLine(text);
        }
    }

    private sealed class RPCError : Exception
    {
        public int Code { get; }
        public RPCError(int code, string message) : base(message) { Code = code; }
    }

    private static void Handle(JsonObject message)
    {
        if (message["method"]?.GetValue<string>() is not { } method) return; // 클라이언트의 응답은 무시
        var id = message["id"]?.DeepClone();
        var hasId = message.ContainsKey("id");
        var parameters = message["params"] as JsonObject ?? new JsonObject();
        _ = Task.Run(async () =>
        {
            void Reply(string key, JsonNode value)
            {
                if (!hasId) return;
                try { Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), [key] = value }); }
                catch (Exception e)
                {
                    Log($"응답 전송 실패 ({method}): {e}");
                    Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = -32603, ["message"] = e.Message } });
                }
            }
            try
            {
                var result = await Dispatch(method, parameters).ConfigureAwait(false);
                Reply("result", result);
            }
            catch (RPCError e)
            {
                Reply("error", new JsonObject { ["code"] = e.Code, ["message"] = e.Message });
            }
            catch (Exception e)
            {
                Log($"요청 처리 오류 ({method}): {e}");
                Reply("error", new JsonObject { ["code"] = -32603, ["message"] = e.Message });
            }
        });
    }

    private static async Task<JsonObject> Dispatch(string method, JsonObject p)
    {
        switch (method)
        {
            case "initialize":
                var requested = p["protocolVersion"]?.GetValue<string>();
                return new JsonObject
                {
                    ["protocolVersion"] = requested ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "learningx-viewer", ["title"] = "LMS View (LearningX)", ["version"] = ServerVersion },
                    ["instructions"] = MCPTools.Instructions
                };
            case "ping":
                return new JsonObject();
            case "tools/list":
                return new JsonObject { ["tools"] = MCPTools.Definitions() };
            case "tools/call":
                var name = p["name"]?.GetValue<string>() ?? throw new RPCError(-32602, "name 이 필요합니다");
                var args = p["arguments"] as JsonObject ?? new JsonObject();
                Log("tools/call " + name);
                try
                {
                    var text = await MCPTools.Call(name, new MCPArgs(args)).ConfigureAwait(false);
                    return new JsonObject
                    {
                        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
                        ["isError"] = false
                    };
                }
                catch (MCPToolError e) when (e.UnknownTool)
                {
                    throw new RPCError(-32602, e.Message);
                }
                catch (Exception e)
                {
                    return new JsonObject
                    {
                        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "오류: " + MCPTools.Describe(e) }),
                        ["isError"] = true
                    };
                }
            case "resources/list":
                return new JsonObject { ["resources"] = new JsonArray() };
            case "resources/templates/list":
                return new JsonObject { ["resourceTemplates"] = new JsonArray() };
            case "prompts/list":
                return new JsonObject { ["prompts"] = new JsonArray() };
            default:
                if (method.StartsWith("notifications/", StringComparison.Ordinal)) return new JsonObject();
                throw new RPCError(-32601, "Method not found: " + method);
        }
    }
}

public sealed class MCPToolError : Exception
{
    public bool UnknownTool { get; }
    public MCPToolError(string message, bool unknownTool = false) : base(message) { UnknownTool = unknownTool; }
}

/// tools/call 인자 읽기 도우미
public sealed class MCPArgs
{
    public JsonObject Raw { get; }
    public MCPArgs(JsonObject raw) { Raw = raw; }

    public int? Int(string key)
    {
        if (Raw[key] is not JsonValue v) return null;
        if (v.GetValueKind() == JsonValueKind.Number) return (int)v.GetValue<double>();
        if (v.GetValueKind() == JsonValueKind.String && int.TryParse(v.GetValue<string>(), out var i)) return i;
        return null;
    }

    public int RequireInt(string key) => Int(key) ?? throw new MCPToolError($"'{key}'(정수) 인자가 필요합니다.");

    public string? String(string key)
    {
        if (Raw[key] is not JsonValue v) return null;
        return v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>() is { Length: > 0 } s ? s : null,
            JsonValueKind.Number => v.ToJsonString(),
            _ => null
        };
    }

    public string RequireString(string key) => String(key) ?? throw new MCPToolError($"'{key}'(문자열) 인자가 필요합니다.");

    public bool? Bool(string key)
    {
        if (Raw[key] is not JsonValue v) return null;
        return v.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => (v.GetValue<string>() ?? "").ToLowerInvariant() is "true" or "1" or "yes",
            _ => null
        };
    }
}
