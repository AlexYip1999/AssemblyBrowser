using Mono.Cecil;

namespace AssemblyBrowser.Core;

public class AssemblyIndex
{
    private readonly Dictionary<string, AssemblyDefinition> _assemblies = new();
    private readonly Dictionary<string, TypeDefinition> _typeIndex = new();
    private readonly Dictionary<string, List<(string TypeName, MethodDefinition Method)>> _methodIndex = new();
    private readonly Dictionary<string, List<(string TypeName, PropertyDefinition Prop)>> _propertyIndex = new();
    private string _basePath = "";

    public IReadOnlyList<AssemblySummary> Assemblies { get; private set; } = [];

    public void LoadDirectory(string directoryPath)
    {
        _basePath = directoryPath;
        _assemblies.Clear();
        _typeIndex.Clear();
        _methodIndex.Clear();
        _propertyIndex.Clear();

        foreach (var dllPath in Directory.GetFiles(directoryPath, "*.dll"))
        {
            try
            {
                var asm = AssemblyDefinition.ReadAssembly(dllPath);
                _assemblies[dllPath] = asm;
                IndexAssembly(dllPath, asm);
            }
            catch
            {
                // skip non-.NET DLLs (native, etc.)
            }
        }

        Assemblies = _assemblies.Select(kvp =>
        {
            var asm = kvp.Value;
            return new AssemblySummary(
                asm.Name.Name,
                asm.MainModule.Types.Count,
                kvp.Key
            );
        }).OrderBy(s => s.Name).ToList();
    }

    private void IndexAssembly(string dllPath, AssemblyDefinition asm)
    {
        foreach (var type in asm.MainModule.Types)
        {
            IndexType(dllPath, type, "");
        }
    }

    private void IndexType(string dllPath, TypeDefinition type, string declaringPrefix)
    {
        var fullName = string.IsNullOrEmpty(declaringPrefix)
            ? type.FullName
            : declaringPrefix + "/" + type.Name;

        if (!string.IsNullOrEmpty(type.FullName))
        {
            _typeIndex[type.FullName] = type;
            _typeIndex[type.FullName.ToLowerInvariant()] = type;
            _typeIndex[type.Name] = type;
            _typeIndex[type.Name.ToLowerInvariant()] = type;
        }

        var asmName = Path.GetFileNameWithoutExtension(dllPath);

        foreach (var method in type.Methods.Where(m => m.IsPublic && !m.IsGetter && !m.IsSetter && !m.IsConstructor))
        {
            var name = method.Name.ToLowerInvariant();
            if (!_methodIndex.ContainsKey(name))
                _methodIndex[name] = [];
            _methodIndex[name].Add((type.FullName, method));
        }

        foreach (var prop in type.Properties.Where(p =>
            (p.GetMethod?.IsPublic ?? false) || (p.SetMethod?.IsPublic ?? false)))
        {
            var name = prop.Name.ToLowerInvariant();
            if (!_propertyIndex.ContainsKey(name))
                _propertyIndex[name] = [];
            _propertyIndex[name].Add((type.FullName, prop));
        }

        foreach (var nested in type.NestedTypes)
        {
            IndexType(dllPath, nested, type.FullName);
        }
    }

    public List<SearchResult> Search(string keyword, int maxResults = 50)
    {
        var results = new List<SearchResult>();
        var kw = keyword.ToLowerInvariant();

        foreach (var (key, type) in _typeIndex)
        {
            if (results.Count >= maxResults) break;
            if (key.EndsWith(kw) || key.Contains(kw))
            {
                if (!results.Any(r => r.FullName == type.FullName && r.Kind != "Method" && r.Kind != "Property"))
                {
                    results.Add(new SearchResult(type.FullName, GetKind(type),
                        type.Module.Assembly.Name.Name, ""));
                }
            }
        }

        foreach (var (methodName, methods) in _methodIndex.Where(kv => kv.Key.Contains(kw)))
        {
            foreach (var (typeName, method) in methods)
            {
                if (results.Count >= maxResults) break;
                results.Add(new SearchResult(method.Name, "Method",
                    method.Module.Assembly.Name.Name, typeName));
            }
        }

        foreach (var (propName, props) in _propertyIndex.Where(kv => kv.Key.Contains(kw)))
        {
            foreach (var (typeName, prop) in props)
            {
                if (results.Count >= maxResults) break;
                results.Add(new SearchResult(prop.Name, "Property",
                    prop.Module.Assembly.Name.Name, typeName));
            }
        }

        return results.Take(maxResults).ToList();
    }

    public TypeInfo? GetTypeDetail(string fullName)
    {
        TypeDefinition? type = null;

        if (_typeIndex.TryGetValue(fullName, out type) ||
            _typeIndex.TryGetValue(fullName.ToLowerInvariant(), out type))
        {
            return MapType(type);
        }

        return null;
    }

    private TypeInfo MapType(TypeDefinition type)
    {
        return new TypeInfo(
            FullName: type.FullName,
            Namespace: type.Namespace,
            Name: type.Name,
            BaseType: type.BaseType?.FullName ?? "",
            Interfaces: type.Interfaces.Select(i => i.InterfaceType.FullName).ToArray(),
            IsPublic: type.IsPublic,
            IsAbstract: type.IsAbstract,
            IsSealed: type.IsSealed,
            IsEnum: type.IsEnum,
            IsInterface: type.IsInterface,
            IsStruct: type.IsValueType && !type.IsEnum && !type.IsPrimitive,
            Methods: type.Methods
                .Where(m => m.IsPublic && !m.IsGetter && !m.IsSetter && !m.IsConstructor && !m.IsSpecialName)
                .Select(m => new MethodInfo(
                    m.Name,
                    m.ReturnType.FullName,
                    m.Parameters.Select(p => p.ParameterType.FullName).ToArray(),
                    m.Parameters.Select(p => p.Name).ToArray(),
                    m.IsPublic, m.IsStatic, m.IsVirtual
                )).ToArray(),
            Properties: type.Properties
                .Where(p => (p.GetMethod?.IsPublic ?? false) || (p.SetMethod?.IsPublic ?? false))
                .Select(p => new PropertyInfo(
                    p.Name, p.PropertyType.FullName,
                    p.GetMethod != null, p.SetMethod != null,
                    p.GetMethod?.IsPublic ?? p.SetMethod?.IsPublic ?? false,
                    (p.GetMethod?.IsStatic ?? false) || (p.SetMethod?.IsStatic ?? false)
                )).ToArray(),
            Fields: type.Fields
                .Where(f => f.IsPublic)
                .Select(f => new FieldInfo(
                    f.Name, f.FieldType.FullName,
                    f.IsPublic, f.IsStatic
                )).ToArray(),
            AssemblyName: type.Module.Assembly.Name.Name
        );
    }

    private static string GetKind(TypeDefinition type)
    {
        if (type.IsEnum) return "Enum";
        if (type.IsInterface) return "Interface";
        if (type.IsValueType) return "Struct";
        return "Class";
    }

    public void Dispose()
    {
        foreach (var asm in _assemblies.Values)
            asm.Dispose();
        _assemblies.Clear();
    }
}
