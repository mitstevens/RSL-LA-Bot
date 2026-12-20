using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
// Usage: Dump <interop dir> <output file> [assembly name prefix, default "Unity." (the game's own code)]
var dir = args[0]; var outp = args[1]; var prefix = args.Length > 2 ? args[2] : "Unity.";
var sb = new StringBuilder();
foreach (var f in Directory.GetFiles(dir, "*.dll")) {
  var asm = Path.GetFileNameWithoutExtension(f);
  if (!asm.StartsWith(prefix) || asm.StartsWith("UnityEngine")) continue;
  using var fs = File.OpenRead(f); using var pe = new PEReader(fs);
  if (!pe.HasMetadata) continue;
  var md = pe.GetMetadataReader();
  var prov = new SigProv(md);
  foreach (var th in md.TypeDefinitions) {
    var td = md.GetTypeDefinition(th);
    var name = md.GetString(td.Name); var ns = md.GetString(td.Namespace);
    if (td.GetDeclaringType() is var dt && !dt.IsNil) { var d = md.GetTypeDefinition(dt); ns = md.GetString(d.Namespace) + "." + md.GetString(d.Name); }
    var basety = td.BaseType.IsNil ? "" : prov.Name(td.BaseType);
    sb.AppendLine($"T [{asm}] {ns}.{name} : {basety}");
    foreach (var fh in td.GetFields()) { var fd = md.GetFieldDefinition(fh); string ft; try { ft = fd.DecodeSignature(prov, null); } catch { ft="?"; } sb.AppendLine($"  F {ft} {md.GetString(fd.Name)}"); }
    foreach (var ph in td.GetProperties()) { var pd = md.GetPropertyDefinition(ph); string pt; try { pt = pd.DecodeSignature(prov, null).ReturnType; } catch { pt="?"; } sb.AppendLine($"  P {pt} {md.GetString(pd.Name)}"); }
    foreach (var mh in td.GetMethods()) { var m = md.GetMethodDefinition(mh); var mn = md.GetString(m.Name); if (mn.StartsWith("get_")||mn.StartsWith("set_")) continue; string sig; try { var s = m.DecodeSignature(prov, null); var names = new string[s.ParameterTypes.Length]; foreach (var ph in m.GetParameters()) { var p = md.GetParameter(ph); if (p.SequenceNumber > 0 && p.SequenceNumber <= names.Length) names[p.SequenceNumber - 1] = md.GetString(p.Name); } sig = s.ReturnType + " " + mn + "(" + string.Join(", ", s.ParameterTypes.Select((t, i) => names[i] is { Length: > 0 } n ? t + " " + n : t)) + ")"; } catch { sig = mn + "(?)"; } var st = (m.Attributes & System.Reflection.MethodAttributes.Static)!=0 ? "static ":""; sb.AppendLine($"  M {st}{sig}"); }
  }
}
File.WriteAllText(outp, sb.ToString());
class SigProv : ISignatureTypeProvider<string, object?> {
  MetadataReader md; public SigProv(MetadataReader m){md=m;}
  public string Name(EntityHandle h) => h.Kind switch { HandleKind.TypeDefinition => GetTypeFromDefinition(md,(TypeDefinitionHandle)h,0), HandleKind.TypeReference => GetTypeFromReference(md,(TypeReferenceHandle)h,0), HandleKind.TypeSpecification => "spec", _ => "?" };
  public string GetArrayType(string e, ArrayShape s)=>e+"[,]"; public string GetByReferenceType(string e)=>"ref "+e;
  public string GetFunctionPointerType(MethodSignature<string> s)=>"fnptr"; public string GetGenericInstantiation(string g, System.Collections.Immutable.ImmutableArray<string> a)=>g.Split('`')[0]+"<"+string.Join(",",a)+">";
  public string GetGenericMethodParameter(object? c,int i)=>"!!"+i; public string GetGenericTypeParameter(object? c,int i)=>"!"+i;
  public string GetModifiedType(string m,string u,bool r)=>u; public string GetPinnedType(string e)=>e; public string GetPointerType(string e)=>e+"*";
  public string GetPrimitiveType(PrimitiveTypeCode t)=>t.ToString().ToLower(); public string GetSZArrayType(string e)=>e+"[]";
  public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k){var d=r.GetTypeDefinition(h);return r.GetString(d.Name);}
  public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k){var d=r.GetTypeReference(h);return r.GetString(d.Name);}
  public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k)=>"spec";
}
