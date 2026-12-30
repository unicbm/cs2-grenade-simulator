using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cs2Grenades.Geometry;
using SharpGLTF.Schema2;
using SkiaSharp;
using ValveResourceFormat.IO;

namespace Cs2Grenades;

// Local VPK assets only. VRF owns Source 2 decoding; this packs its glTF output for the workbench.
static class VisualExport
{
    const string Version = "visual-v8";
    static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Builds = new();
    static readonly SemaphoreSlim ExportGate = new(1);
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static Task<string> Load(string gameRoot, string map)
    {
        if (string.IsNullOrEmpty(map) || map.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new ArgumentException("Invalid map name.");
        var (core, level) = Cs2AssetLocator.ResolveVpks(gameRoot, map);
        var revision = $"{File.GetLastWriteTimeUtc(core).Ticks:x}-{File.GetLastWriteTimeUtc(level).Ticks:x}";
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Cs2Grenades", "maps", map, revision, Version);
        var entry = Builds.GetOrAdd(directory, key => new(() => Build(gameRoot, map, key)));
        var task = entry.Value;
        // A polling client must observe the fault before the next load can retry.
        if (task.IsFaulted || task.IsCanceled || (task.IsCompletedSuccessfully && !IsReady(directory)))
            Builds.TryRemove(KeyValuePair.Create(directory, entry));
        return task;
    }

    static bool IsReady(string directory) =>
        File.Exists(Path.Combine(directory, "scene.json")) && File.Exists(Path.Combine(directory, "geometry.bin.gz"));

    static async Task<string> Build(string gameRoot, string map, string directory)
    {
        if (IsReady(directory)) return directory;
        await ExportGate.WaitAsync();
        try
        {
            Directory.CreateDirectory(directory);
            // Hosts on different ports can share a cache. Never race their texture writers.
            using var lease = new FileStream(Path.Combine(directory, "export.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            if (IsReady(directory)) return directory;
            await Task.Run(() => Export(gameRoot, map, directory));
            return directory;
        }
        finally
        {
            ExportGate.Release();
            // A first import temporarily holds decoded high-resolution map resources.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
        }
    }

    static void Export(string gameRoot, string map, string directory)
    {
        string raw = Path.Combine(directory, "source-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raw);
        try
        {
            var (baseVpk, mapVpk) = Cs2AssetLocator.ResolveVpks(gameRoot, map);
            using var loader = new GameFileLoader(null, null);
            loader.AddPackageToSearch(mapVpk);
            loader.AddPackageToSearch(baseVpk);
            using var world = loader.LoadFile($"maps/{map}/world.vwrld_c")
                ?? throw new FileNotFoundException($"Missing visual world for {map}.");
            var exporter = new GltfModelExporter(loader)
            {
                ExportAnimations = false,
                ExportExtras = true,
                ProgressReporter = new Progress<string>()
            };
            Console.WriteLine($"Reading {map} models and materials ...");
            string source = Path.Combine(raw, "map.gltf");
            exporter.Export(world, source);
            Console.WriteLine($"Packing {map} for browser ...");
            Pack(source, directory, loader, VisualEntities.ReadSources(loader, map));
        }
        finally
        {
            // Only remove transient files written by this invocation.
            Directory.Delete(raw, recursive: true);
        }
    }

    internal static void Pack(string source, string directory, GameFileLoader loader, IReadOnlyList<MapEntitySource> entities)
    {
        var model = ModelRoot.Load(source);
        var materials = new List<object>();
        var tintMasks = new Dictionary<string,string>();
        int textureCount = 0;
        var textures = new Dictionary<(int Image, string? Alpha, string? Occlusion), (string Texture, bool Occlusion)>();
        foreach (var material in model.LogicalMaterials)
        {
            var channel = material.FindChannel("BaseColor");
            var color = channel is { } baseColor ? (Vector4)baseColor.Parameters.Single(p => p.ValueType == typeof(Vector4)).Value : Vector4.One;
            string? texture = null;
            string? occlusionPath = NativeOcclusionPath(material);
            bool hasOcclusion = false;
            // Current VRF glTF export can drop g_tColor.a when adapting shader channels.
            // Restore only the alpha of materials which explicitly use it; retain the exported RGB.
            string? alphaPath = material.Alpha != AlphaMode.OPAQUE
                ? material.Extras?["vmat"]?["TextureParams"]?["g_tColor"]?.GetValue<string>() : null;
            if (channel?.Texture?.PrimaryImage is { } image)
            {
                if (!textures.TryGetValue((image.LogicalIndex, alphaPath, occlusionPath), out var packed))
                {
                    using var exported = SKBitmap.Decode(image.Content.Content.ToArray());
                    using var nativeResource = alphaPath is not null ? loader.LoadFileCompiled(alphaPath)
                        ?? throw new FileNotFoundException(alphaPath) : null;
                    using var original = nativeResource is null ? null : ((ValveResourceFormat.ResourceTypes.Texture)nativeResource.DataBlock!).GenerateBitmap();
                    using var bitmap = original is null ? exported.Copy() : RestoreAlpha(exported, original);
                    float scale = Math.Min(1, 1024f / Math.Max(bitmap.Width, bitmap.Height));
                    using var resized = bitmap.Resize(new SKImageInfo(Math.Max(1, (int)(bitmap.Width * scale)),
                        Math.Max(1, (int)(bitmap.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    if (occlusionPath is not null)
                    {
                        using var aoResource = loader.LoadFileCompiled(occlusionPath)
                            ?? throw new FileNotFoundException(occlusionPath);
                        var aoTexture = (ValveResourceFormat.ResourceTypes.Texture)aoResource.DataBlock!;
                        uint mip = 0; while (mip + 1 < aoTexture.NumMipLevels && Math.Max(aoTexture.Width, aoTexture.Height) >> (int)mip > 1024) mip++;
                        using var ao = aoTexture.GenerateBitmap(mipLevel: mip);
                        hasOcclusion = PackOcclusion(resized, ao);
                    }
                    // PNG preserves albedo RGB even where AO alpha is zero. Alpha is data here, not opacity.
                    if (!hasOcclusion && textures.TryGetValue((image.LogicalIndex, alphaPath, null), out var ordinary)) texture = ordinary.Texture;
                    else
                    {
                        texture = $"t{textureCount++}." + (hasOcclusion ? "png" : "webp");
                        using var encoded = resized.Encode(hasOcclusion ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Webp, 94);
                        using var output = File.Create(Path.Combine(directory, texture));
                        encoded.SaveTo(output);
                        // All-white AO is the ordinary albedo. Preserve sharing across materials/shaders.
                        if (!hasOcclusion && occlusionPath is not null) textures.Add((image.LogicalIndex, alphaPath, null), (texture, false));
                    }
                    textures.Add((image.LogicalIndex, alphaPath, occlusionPath), (texture, hasOcclusion));
                }
                else { texture = packed.Texture; hasOcclusion = packed.Occlusion; }
            }
            var shader = material.Extras?["vmat"]?["ShaderName"]?.GetValue<string>();
            bool unlit = shader == "csgo_unlitgeneric.vfx";
            bool additive = unlit && material.Extras?["vmat"]?["IntParams"]?["F_BLEND_MODE"]?.GetValue<int>() == 4;
            bool water = shader == "csgo_water_fancy.vfx";
            var sampler = channel?.Texture?.Sampler;
            materials.Add(new
            {
                color = new[] { color.X, color.Y, color.Z, color.W },
                texture, ambientOcclusion = hasOcclusion, water, unlit, additive,
                tintMask = ExportTintMask(material.Extras?["vmat"], loader, directory, tintMasks),
                overlay = IsOverlay(material), name = material.Name,
                alpha = additive ? "BLEND" : material.Alpha.ToString(),
                cutoff = material.AlphaCutoff, doubleSided = material.DoubleSided,
                wrapS = (int)(sampler?.WrapS ?? TextureWrapMode.REPEAT),
                wrapT = (int)(sampler?.WrapT ?? TextureWrapMode.REPEAT)
            });
        }
        // VRF bakes Source inches/Z-up into glTF meters/Y-up. Undo it after each node's world transform.
        var sourceToGltf = Matrix4x4.CreateScale(.0254f) * Matrix4x4.CreateFromQuaternion(
            Quaternion.CreateFromYawPitchRoll(0, -MathF.PI / 2, -MathF.PI / 2));
        Matrix4x4.Invert(sourceToGltf, out var gltfToSource);
        var batches = new Dictionary<(int Material, int X, int Y, int Z), Batch>();
        var entityMeshes = entities.SelectMany(e => e.MeshNames.Select(name => (name,e))).ToLookup(p => p.name, p => p.e);
        foreach (var node in model.LogicalNodes)
        {
            if (node.Mesh is not { } mesh) continue;
            var transform = node.WorldMatrix * gltfToSource;
            var entityTransform = sourceToGltf * transform;
            var entity = entityMeshes[node.Name].FirstOrDefault(e => VisualEntities.SameTransform(e.Transform, entityTransform));
            if (entity is { Enabled: false }) continue;
            if (!Matrix4x4.Invert(transform, out var inverse)) throw new InvalidDataException("Non-invertible map transform");
            var normalTransform = Matrix4x4.Transpose(inverse);
            foreach (var primitive in mesh.Primitives)
            {
                if (primitive.Material is not { } material) continue;
                // Source-only tool volumes and additive/multiply FX are not opaque architecture.
                var vmat = material.Extras?["vmat"];
                string shader = vmat?["ShaderName"]?.GetValue<string>() ?? "";
                string name = vmat?["Name"]?.GetValue<string>() ?? "";
                if (name.StartsWith("materials/tools/", StringComparison.Ordinal)
                    || shader is "sky.vfx" or "csgo_effects.vfx" or "csgo_static_overlay.vfx") continue;
                var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
                var normals = primitive.GetVertexAccessor("NORMAL")?.AsVector3Array();
                bool overlay = IsOverlay(material);
                Vector3 Position(int index) => positions[index] - (overlay && normals is not null ? normals[index] * (0.01f / 0.0254f) : Vector3.Zero);
                var channel = material.FindChannel("BaseColor");
                var uv = primitive.GetVertexAccessor($"TEXCOORD_{channel?.TextureCoordinate ?? 0}")?.AsVector2Array();
                var indices = primitive.GetIndices().ToArray();
                if (transform.GetDeterminant() < 0)
                    for (int i = 0; i < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
                if (indices.Length == 0) continue;
                Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
                foreach (var index in indices)
                {
                    var p = Vector3.Transform(Position((int)index), transform);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                var center = (min + max) / 2;
                var key = (material.LogicalIndex, (int)MathF.Floor(center.X / 1024),
                    (int)MathF.Floor(center.Y / 1024), (int)MathF.Floor(center.Z / 256));
                if (!batches.TryGetValue(key, out var batch)) batches.Add(key, batch = new(material.LogicalIndex));
                batch.Min = Vector3.Min(batch.Min, min); batch.Max = Vector3.Max(batch.Max, max);
                var remap = new Dictionary<uint, uint>();
                foreach (var index in indices)
                {
                    if (!remap.TryGetValue(index, out uint mapped))
                    {
                        mapped = (uint)(batch.Vertices.Count / 8); remap.Add(index, mapped);
                        var p = Vector3.Transform(Position((int)index), transform);
                        var n = normals is null ? Vector3.UnitZ : Vector3.Normalize(Vector3.TransformNormal(normals[(int)index], normalTransform));
                        var t = uv?[(int)index] ?? Vector2.Zero;
                        batch.Vertices.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z, t.X, t.Y]);
                    }
                    batch.Indices.Add(mapped);
                }
            }
        }
        var chunks = new List<object>();
        int offset = 0, triangles = 0, vertexBase = 0;
        int vertexFloats = batches.Values.Sum(b => b.Vertices.Count);
        using (var file = File.Create(Path.Combine(directory, "geometry.bin.gz")))
        using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        using (var writer = new BinaryWriter(gzip))
        {
            foreach (var batch in batches.Values)
                foreach (float value in batch.Vertices) writer.Write(value);
            foreach (var batch in batches.Values)
            {
                foreach (uint index in batch.Indices) writer.Write(index + (uint)vertexBase);
                chunks.Add(new { material = batch.Material, entity = "", offset, vertices = batch.Vertices.Count / 8,
                    count = batch.Indices.Count, min = new[] { batch.Min.X, batch.Min.Y, batch.Min.Z },
                    max = new[] { batch.Max.X, batch.Max.Y, batch.Max.Z } });
                offset += batch.Indices.Count * 4;
                vertexBase += batch.Vertices.Count / 8;
                triangles += batch.Indices.Count / 3;
            }
        }
        var manifest = new { version = 8, triangles, vertexFloats, materials, chunks };
        string pending = Path.Combine(directory, "scene.pending.json");
        File.WriteAllText(pending, JsonSerializer.Serialize(manifest, Json));
        File.Move(pending, Path.Combine(directory, "scene.json"), overwrite: true);
        Console.WriteLine($"Visual ready: {triangles:N0} triangles, {chunks.Count} batches, {textureCount} textures");
    }

    // VRF complex.frag: csgo_complex and csgo_generic sample g_tAmbientOcclusion.r at the
    // primary UV unless secondary/forced UV2 is enabled. Do not guess layered or other shaders.
    internal static string? NativeOcclusionPath(Material material)
    {
        if (material.Alpha != AlphaMode.OPAQUE || material.FindChannel("BaseColor")?.TextureCoordinate != 0) return null;
        var vmat = material.Extras?["vmat"]; var flags = vmat?["IntParams"];
        string? shader = vmat?["ShaderName"]?.GetValue<string>();
        if (shader is not ("csgo_complex.vfx" or "csgo_lightmappedgeneric.vfx" or "csgo_vertexlitgeneric.vfx")) return null;
        if (flags?["F_SECONDARY_UV"]?.GetValue<int>() == 1
            && flags?["g_bUseSecondaryUvForAmbientOcclusion"]?.GetValue<int>() != 0) return null;
        foreach (string flag in new[] { "F_FORCE_UV2", "g_bUseSecondaryUvForAmbientOcclusion", "F_LAYERS", "F_UNLIT", "F_FULLBRIGHT" })
            if (flags?[flag]?.GetValue<int>() is > 0) return null;
        return vmat?["TextureParams"]?["g_tAmbientOcclusion"]?.GetValue<string>();
    }

    internal static bool PackOcclusion(SKBitmap color, SKBitmap ambient)
    {
        if (color.ColorType != SKColorType.Rgba8888 || color.AlphaType != SKAlphaType.Unpremul)
            throw new InvalidDataException("Ambient occlusion requires unpremultiplied RGBA colors");
        using var resized = ambient.Resize(color.Info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var pixels = color.GetPixelSpan(); var ao = resized.GetPixelSpan();
        bool nonWhite = false;
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i + 3] = ao[i]; nonWhite |= ao[i] != 255; }
        return nonWhite;
    }

    static string? ExportTintMask(JsonNode? vmat, GameFileLoader loader, string directory, Dictionary<string, string> masks)
    {
        if (vmat?["IntParams"]?["F_TINT_MASK"]?.GetValue<int>() != 1) return null;
        string path = vmat["TextureParams"]?["g_tTintMask"]?.GetValue<string>()
            ?? throw new InvalidDataException("Missing tint mask");
        if (masks.TryGetValue(path, out var name)) return name;
        using var resource = loader.LoadFileCompiled(path) ?? throw new FileNotFoundException(path);
        var texture = (ValveResourceFormat.ResourceTypes.Texture)resource.DataBlock!;
        uint mip = 0;
        while (mip + 1 < texture.NumMipLevels && Math.Max(texture.Width, texture.Height) >> (int)mip > 1024) mip++;
        using var bitmap = texture.GenerateBitmap(mipLevel: mip);
        name = $"m{masks.Count}.webp";
        using var data = bitmap.Encode(SKEncodedImageFormat.Webp, 100);
        using var output = File.Create(Path.Combine(directory, name));
        data.SaveTo(output);
        masks.Add(path, name);
        return name;
    }

    internal static bool IsOverlay(Material material)
    {
        var vmat = material.Extras?["vmat"];
        var ints = vmat?["IntParams"];
        string shader = vmat?["ShaderName"]?.GetValue<string>() ?? "";
        return new[] { "F_OVERLAY", "F_DEPTHBIAS", "F_DEPTH_BIAS" }.Any(k => ints?[k]?.GetValue<int>() == 1)
            || shader.EndsWith("static_overlay.vfx", StringComparison.Ordinal) || shader == "citadel_overlay.vfx";
    }

    internal static SKBitmap RestoreAlpha(SKBitmap color, SKBitmap original)
    {
        var result = color.Resize(new SKImageInfo(color.Width, color.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            new SKSamplingOptions(SKFilterMode.Nearest));
        using var alpha = original.Resize(result.Info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var pixels = result.GetPixelSpan(); var mask = alpha.GetPixelSpan();
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = mask[i];
        return result;
    }

    sealed class Batch(int material)
    {
        public int Material { get; } = material;
        public List<float> Vertices { get; } = [];
        public List<uint> Indices { get; } = [];
        public Vector3 Min = new(float.PositiveInfinity), Max = new(float.NegativeInfinity);
    }
}
