namespace AssemblyBrowser.Core;

public record TypeInfo(
    string FullName,
    string Namespace,
    string Name,
    string BaseType,
    string[] Interfaces,
    bool IsPublic,
    bool IsAbstract,
    bool IsSealed,
    bool IsEnum,
    bool IsInterface,
    bool IsStruct,
    MethodInfo[] Methods,
    PropertyInfo[] Properties,
    FieldInfo[] Fields,
    string AssemblyName
);

public record MethodInfo(
    string Name,
    string ReturnType,
    string[] ParameterTypes,
    string[] ParameterNames,
    bool IsPublic,
    bool IsStatic,
    bool IsVirtual
);

public record PropertyInfo(
    string Name,
    string PropertyType,
    bool HasGetter,
    bool HasSetter,
    bool IsPublic,
    bool IsStatic
);

public record FieldInfo(
    string Name,
    string FieldType,
    bool IsPublic,
    bool IsStatic
);

public record AssemblySummary(
    string Name,
    int TypeCount,
    string FullPath
);

public record SearchResult(
    string FullName,
    string Kind,       // "Class", "Interface", "Struct", "Enum", "Method", "Property", "Field"
    string AssemblyName,
    string DeclaringType // for members
);
