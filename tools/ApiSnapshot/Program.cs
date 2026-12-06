using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: ApiSnapshot <candidate-directory> <output-json> <revision>");
    return 2;
}

var assemblies = new List<ApiAssembly>();
foreach (string path in Directory.EnumerateFiles(args[0], "*.nupkg", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
{
    using var package = ZipFile.OpenRead(path);
    foreach (var entry in package.Entries)
    {
        var parts = entry.FullName.Split('/');
        if (parts.Length != 3 || parts[0] != "lib" ||
            !parts[2].StartsWith("Laveyana.Maui.UI", StringComparison.Ordinal) ||
            !parts[2].EndsWith(".dll", StringComparison.Ordinal))
            continue;

        using var entryStream = entry.Open();
        using var image = new MemoryStream();
        entryStream.CopyTo(image);
        image.Position = 0;
        using var pe = new PEReader(image);
        assemblies.Add(new AssemblyApi(pe.GetMetadataReader()).Read(parts[1]));
    }
}

var expected = new[] { "Laveyana.Maui.UI", "Laveyana.Maui.UI.Android", "Laveyana.Maui.UI.Windows" };
if (!assemblies.Select(item => item.Name).Distinct().Order(StringComparer.Ordinal).SequenceEqual(expected) ||
    assemblies.Any(item => item.PublicApi.Length == 0) ||
    !assemblies.Any(item => item.GeneratorContracts.Length > 0) ||
    assemblies.Select(item => (item.Name, item.Framework)).Distinct().Count() != assemblies.Count)
    throw new InvalidDataException("Expected public API for three unique library packages and the generator runtime contracts.");

var snapshot = new
{
    Schema = 1,
    Revision = args[2],
    Assemblies = assemblies.OrderBy(item => item.Name, StringComparer.Ordinal)
        .ThenBy(item => item.Framework, StringComparer.Ordinal).ToArray(),
};
string destination = Path.GetFullPath(args[1]);
Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
File.WriteAllText(destination, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }) + "\n");
Console.WriteLine($"Exported {assemblies.Sum(item => item.PublicApi.Length)} public types and " +
    $"{assemblies.Sum(item => item.GeneratorContracts.Length)} generator runtime types across {assemblies.Count} assemblies.");
return 0;

sealed record ApiAssembly(string Name, string Framework, ApiType[] PublicApi, ApiType[] GeneratorContracts);

sealed record ApiType(string Name, string Base, string[] Interfaces, int Flags, string[] TypeParameters,
    string[] Attributes, string[] Fields, string[] Methods, string[] Properties, string[] Events);

sealed class AssemblyApi(MetadataReader reader)
{
    private readonly TypeNames _names = new();

    internal ApiAssembly Read(string framework)
    {
        var types = reader.TypeDefinitions.Where(Visible).Select(ReadType).OrderBy(type => type.Name, StringComparer.Ordinal).ToArray();
        return new(Name(reader.GetAssemblyDefinition().Name), framework,
            types.Where(type => !IsGeneratorContract(type)).ToArray(), types.Where(IsGeneratorContract).ToArray());
    }

    private static bool IsGeneratorContract(ApiType type) =>
        type.Name.StartsWith("Laveyana.Maui.UI.State.Generated.", StringComparison.Ordinal);

    private bool Visible(TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        return (type.Attributes & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public => true,
            TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem =>
                Visible(type.GetDeclaringType()),
            _ => false,
        };
    }

    private static bool Visible(FieldDefinition field) => (field.Attributes & FieldAttributes.FieldAccessMask) is
        FieldAttributes.Public or FieldAttributes.Family or FieldAttributes.FamORAssem;

    private bool Visible(MethodDefinitionHandle handle) => !handle.IsNil &&
        (reader.GetMethodDefinition(handle).Attributes & MethodAttributes.MemberAccessMask) is
            MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem;

    private ApiType ReadType(TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        var interfaces = type.GetInterfaceImplementations().Select(i => Resolve(reader.GetInterfaceImplementation(i).Interface));
        return new(Resolve(handle), Resolve(type.BaseType), Sort(interfaces), (int)type.Attributes,
            GenericParameters(type.GetGenericParameters()), Attributes(type.GetCustomAttributes()),
            Sort(type.GetFields().Select(reader.GetFieldDefinition).Where(Visible).Select(Field)),
            Sort(type.GetMethods().Where(Visible).Select(Method)),
            Sort(type.GetProperties().Select(reader.GetPropertyDefinition).Select(Property).OfType<string>()),
            Sort(type.GetEvents().Select(reader.GetEventDefinition).Select(Event).OfType<string>()));
    }

    private string Field(FieldDefinition field) =>
        $"{(int)field.Attributes:x} {Name(field.Name)}:{field.DecodeSignature(_names, null)}" +
        Constant(field.GetDefaultValue()) + Annotations(field.GetCustomAttributes());

    private string Method(MethodDefinitionHandle handle)
    {
        var method = reader.GetMethodDefinition(handle);
        var parameters = method.GetParameters().Select(reader.GetParameter).Select(p =>
            $"{p.SequenceNumber}:{Name(p.Name)}:{(int)p.Attributes:x}" + Constant(p.GetDefaultValue()) + Annotations(p.GetCustomAttributes()));
        return $"{(int)method.Attributes:x} {Name(method.Name)} {TypeNames.Format(method.DecodeSignature(_names, null))}" +
            $" [{string.Join(";", GenericParameters(method.GetGenericParameters()))}]" +
            $" ({string.Join(";", parameters)})" + Annotations(method.GetCustomAttributes());
    }

    private string? Property(PropertyDefinition property)
    {
        var access = property.GetAccessors();
        string modes = Accessor(access.Getter) + Accessor(access.Setter);
        return modes.Length == 0 ? null : $"{Name(property.Name)} {TypeNames.Format(property.DecodeSignature(_names, null))}" +
            modes + Constant(property.GetDefaultValue()) + Annotations(property.GetCustomAttributes());
    }

    private string? Event(EventDefinition item)
    {
        var access = item.GetAccessors();
        string modes = Accessor(access.Adder) + Accessor(access.Remover) + Accessor(access.Raiser);
        return modes.Length == 0 ? null : $"{Name(item.Name)}:{Resolve(item.Type)}" + modes + Annotations(item.GetCustomAttributes());
    }

    private string Accessor(MethodDefinitionHandle method) => Visible(method)
        ? " " + Name(reader.GetMethodDefinition(method).Name) : "";

    private string[] GenericParameters(GenericParameterHandleCollection handles) =>
        handles.Select(reader.GetGenericParameter).Select(p =>
            $"{p.Index}:{Name(p.Name)}:{(int)p.Attributes:x} [{string.Join(",", Sort(p.GetConstraints().Select(c =>
                Resolve(reader.GetGenericParameterConstraint(c).Type))))}]" + Annotations(p.GetCustomAttributes())).ToArray();

    private string Annotations(CustomAttributeHandleCollection handles) => " [" + string.Join(";", Attributes(handles)) + "]";

    private string[] Attributes(CustomAttributeHandleCollection handles) => Sort(handles.Select(reader.GetCustomAttribute).Select(a =>
    {
        var type = a.Constructor.Kind switch
        {
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent,
            HandleKind.MethodDefinition => (EntityHandle)reader.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType(),
            _ => default,
        };
        return Resolve(type) + ":" + Convert.ToHexString(reader.GetBlobBytes(a.Value));
    }));

    private string Constant(ConstantHandle handle)
    {
        if (handle.IsNil) return "";
        var constant = reader.GetConstant(handle);
        return $" = {constant.TypeCode}:{Convert.ToHexString(reader.GetBlobBytes(constant.Value))}";
    }

    private string Resolve(EntityHandle handle) => _names.Resolve(reader, handle);
    private string Name(StringHandle handle) => reader.GetString(handle);
    private static string[] Sort(IEnumerable<string> values) => values.Order(StringComparer.Ordinal).ToArray();
}

sealed class TypeNames : ISignatureTypeProvider<string, object?>
{
    internal string Resolve(MetadataReader reader, EntityHandle handle) => handle.IsNil ? "" : handle.Kind switch
    {
        HandleKind.TypeDefinition => GetTypeFromDefinition(reader, (TypeDefinitionHandle)handle, 0),
        HandleKind.TypeReference => GetTypeFromReference(reader, (TypeReferenceHandle)handle, 0),
        HandleKind.TypeSpecification => GetTypeFromSpecification(reader, null, (TypeSpecificationHandle)handle, 0),
        _ => throw new InvalidDataException($"Unsupported type handle {handle.Kind}."),
    };

    internal static string Format(MethodSignature<string> signature) =>
        $"{signature.Header.RawValue:x2}/{signature.GenericParameterCount}/{signature.RequiredParameterCount}" +
        $"({string.Join(",", signature.ParameterTypes)})->{signature.ReturnType}";

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeDefinition(handle);
        var owner = type.GetDeclaringType();
        return owner.IsNil ? Qualified(reader.GetString(type.Namespace), reader.GetString(type.Name)) :
            Resolve(reader, owner) + "+" + reader.GetString(type.Name);
    }

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeReference(handle);
        string name = reader.GetString(type.Name);
        var scope = type.ResolutionScope;
        if (scope.Kind == HandleKind.TypeReference) return Resolve(reader, scope) + "+" + name;
        string qualified = Qualified(reader.GetString(type.Namespace), name);
        if (scope.Kind != HandleKind.AssemblyReference) return qualified;
        var assembly = reader.GetAssemblyReference((AssemblyReferenceHandle)scope);
        return "[" + reader.GetString(assembly.Name) + "]" + qualified;
    }

    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public string GetArrayType(string elementType, ArrayShape shape) =>
        $"{elementType}[{shape.Rank}:{string.Join(",", shape.Sizes)}:{string.Join(",", shape.LowerBounds)}]";
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPinnedType(string elementType) => elementType + " pinned";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr " + Format(signature);
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
        genericType + "<" + string.Join(",", typeArguments) + ">";
    public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) =>
        unmodifiedType + (isRequired ? " modreq(" : " modopt(") + modifier + ")";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();

    private static string Qualified(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
}
