using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

using var file = File.OpenRead(args[0]);
using var pe = new PEReader(file);
var md = pe.GetMetadataReader();
var resources = pe.PEHeaders.CorHeader!.ResourcesDirectory;
foreach (var handle in md.ManifestResources)
{
    var resource = md.GetManifestResource(handle);
    if (!resource.Implementation.IsNil || md.GetString(resource.Name) != "windows/cloakshader.bundle")
        continue;
    var reader = pe.GetSectionData(resources.RelativeVirtualAddress + checked((int)resource.Offset)).GetReader();
    var length = reader.ReadInt32();
    if (length <= 0 || length > reader.RemainingBytes) throw new InvalidDataException("Invalid resource length");
    var bytes = reader.ReadBytes(length);
    if (!System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(7, bytes.Length)).StartsWith("UnityFS"))
        throw new InvalidDataException("Unexpected shader bundle format");
    File.WriteAllBytes(args[1], bytes);
    return;
}
throw new InvalidDataException("Required Windows shader resource not found");
