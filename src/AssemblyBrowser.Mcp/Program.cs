using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AssemblyBrowser.Core;

namespace AssemblyBrowser.Mcp;

class Program
{
    private static AssemblyIndex _index = new();
    private static string _loadedDir = "";
    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static void Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Length > 0)
        {
            _loadedDir = args[0];
            LoadAssemblies();
            Log($"Loaded {_index.Assemblies.Count} assemblies from {_loadedDir}");
        }

        RunLoop();
    }

    private static void RunLoop()
    {
        while (true)
        {
            var line = Console.ReadLine();
            if (line == null) break;

            JsonNode? request;
            try { request = JsonNode.Parse(line); }
            catch { continue; }
            if (request == null) continue;

            var method = request["method"]?.GetValue<string>() ?? "";
            var id = request["id"];

            switch (method)
            {
                case "initialize":
                    HandleInitialize(id);
                    break;
                case "tools/list":
                    HandleToolsList(id);
                    break;
                case "tools/call":
                    HandleToolsCall(id, request["params"]?["name"]?.GetValue<string>() ?? "",
                        request["params"]?["arguments"]);
                    break;
                default:
                    if (method != "notifications/initialized")
                        WriteError(id, -32601, $"Unknown method: {method}");
                    break;
            }
        }
    }

    private static void HandleInitialize(JsonNode? id)
    {
        WriteResult(id, new JsonObject
        {
            ["protocolVersion"] = "2024-11-05",
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "assembly-browser",
                ["version"] = "1.0.0"
            }
        });
    }

    private static void HandleToolsList(JsonNode? id)
    {
        WriteResult(id, new JsonObject
        {
            ["tools"] = new JsonArray
            {
                Tool("load_assemblies", "加载一个目录下的所有 .NET DLL，建立符号索引",
                    new JsonObject
                    {
                        ["directory"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "要加载的程序集目录路径，如 D:\\game\\Managed"
                        }
                    }),
                Tool("search_symbols", "按名称模糊搜索程序集中的类型、方法和属性",
                    new JsonObject
                    {
                        ["keyword"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "搜索关键词，支持部分名称匹配"
                        },
                        ["max_results"] = new JsonObject
                        {
                            ["type"] = "integer",
                            ["description"] = "最大返回结果数，默认 50"
                        }
                    }),
                Tool("get_type_detail", "获取指定类型的完整定义，包括所有方法、属性和字段",
                    new JsonObject
                    {
                        ["full_name"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "类型的完整限定名，如 Assembly-CSharp.SomeClass"
                        }
                    })
            }
        });
    }

    private static void HandleToolsCall(JsonNode? id, string toolName, JsonNode? args)
    {
        try
        {
            object? result = toolName switch
            {
                "load_assemblies" => LoadAssembliesTool(args),
                "search_symbols" => SearchSymbolsTool(args),
                "get_type_detail" => GetTypeDetailTool(args),
                _ => new { error = $"Unknown tool: {toolName}" }
            };

            var content = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = JsonSerializer.Serialize(result, _jsonOpts)
                }
            };

            WriteResult(id, new JsonObject { ["content"] = content });
        }
        catch (Exception ex)
        {
            var content = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = JsonSerializer.Serialize(new { error = ex.Message }, _jsonOpts)
                }
            };
            WriteResult(id, new JsonObject { ["content"] = content });
        }
    }

    private static object LoadAssembliesTool(JsonNode? args)
    {
        var dir = args?["directory"]?.GetValue<string>() ?? "";
        if (string.IsNullOrEmpty(dir)) dir = _loadedDir;
        if (string.IsNullOrEmpty(dir))
            return new { error = "No directory specified. Use --dll-dir at startup or pass directory parameter." };

        _loadedDir = dir;
        _index.Dispose();
        _index = new AssemblyIndex();
        _index.LoadDirectory(dir);

        return new
        {
            loaded = _index.Assemblies.Count,
            directory = dir,
            assemblies = _index.Assemblies.Select(a => new { a.Name, a.TypeCount }).ToArray()
        };
    }

    private static object SearchSymbolsTool(JsonNode? args)
    {
        var keyword = args?["keyword"]?.GetValue<string>() ?? "";
        if (string.IsNullOrEmpty(keyword))
            return new { error = "keyword is required" };

        var maxResults = args?["max_results"]?.GetValue<int>() ?? 50;

        if (_index.Assemblies.Count == 0)
            return new { error = "No assemblies loaded. Call load_assemblies first." };

        var results = _index.Search(keyword, maxResults);
        return new
        {
            keyword,
            count = results.Count,
            results = results.Select(r => new
            {
                r.FullName,
                r.Kind,
                r.AssemblyName,
                r.DeclaringType
            }).ToArray()
        };
    }

    private static object GetTypeDetailTool(JsonNode? args)
    {
        var fullName = args?["full_name"]?.GetValue<string>() ?? "";
        if (string.IsNullOrEmpty(fullName))
            return new { error = "full_name is required" };

        if (_index.Assemblies.Count == 0)
            return new { error = "No assemblies loaded. Call load_assemblies first." };

        var type = _index.GetTypeDetail(fullName);
        if (type == null)
            return new { found = false, fullName };

        return JsonSerializer.SerializeToNode(type, _jsonOpts)!;
    }

    private static JsonObject Tool(string name, string description, JsonObject inputSchema)
    {
        var required = new JsonArray();
        foreach (var p in inputSchema) required.Add(JsonValue.Create(p.Key));

        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = inputSchema,
                ["required"] = required
            }
        };
    }

    private static void WriteResult(JsonNode? id, JsonNode result)
    {
        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone()
        };

        if (id != null)
            response["result"] = result;

        Console.WriteLine(response.ToJsonString(_jsonOpts));
    }

    private static void WriteError(JsonNode? id, int code, string message)
    {
        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        Console.WriteLine(response.ToJsonString(_jsonOpts));
    }

    private static void Log(string message)
    {
        // stderr 用于日志，MCP 通过 stdin/stdout 通信
        Console.Error.WriteLine($"[assembly-browser] {message}");
    }

    private static void LoadAssemblies()
    {
        if (!string.IsNullOrEmpty(_loadedDir) && Directory.Exists(_loadedDir))
        {
            _index.Dispose();
            _index = new AssemblyIndex();
            _index.LoadDirectory(_loadedDir);
        }
    }
}
