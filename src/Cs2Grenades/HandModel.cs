using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

using SkiaSharp;
using ValveResourceFormat.IO;
using ValveResourceFormat.ResourceTypes.ModelAnimation;
using ValveResourceFormat.ResourceTypes.ModelAnimation2;
using VModel = ValveResourceFormat.ResourceTypes.Model;

namespace Cs2Grenades;

// Models, textures and NM poses live only in the local process and the browser.
internal static class HandModel
{
    static readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyDictionary<string,byte[]>>>> Cache = new();
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static readonly Matrix4x4 SourceToGltf = Matrix4x4.CreateScale(.0254f) * Matrix4x4.CreateFromQuaternion(
        Quaternion.CreateFromYawPitchRoll(0, -MathF.PI / 2, -MathF.PI / 2));
    static readonly Matrix4x4 GltfToSource = Inverse(SourceToGltf);
    static readonly string[] Actions = ["idle", "draw", "pullpin", "throwcharge_high", "throwcharge_mid", "throwcharge_low", "throw_overhand", "throw_underhand"];

    public static Task<IReadOnlyDictionary<string,byte[]>> Load(string gameRoot)
    {
        var entry = Cache.GetOrAdd(gameRoot, root => new(() => Task.Run(() => Build(root))));
        var task = entry.Value;
        if (task.IsFaulted || task.IsCanceled) Cache.TryRemove(KeyValuePair.Create(gameRoot,entry));
        return task;
    }

    static IReadOnlyDictionary<string,byte[]> Build(string gameRoot)
    {
        var files = new Dictionary<string,byte[]>(StringComparer.Ordinal);
        using var loader = new GameFileLoader(null, null);
        loader.AddPackageToSearch(Path.Combine(gameRoot, "pak01_dir.vpk"));
        var materials = new List<object>();
        using var geometry = new MemoryStream();
        using var writer = new BinaryWriter(geometry);
        var models = new Dictionary<string, ModelInfo>();
        var rigs = new Dictionary<string, VModel>();
        void Model(string id, string path)
        {
            using var resource = loader.LoadFile(path) ?? throw new FileNotFoundException(path);
            var native = (VModel)resource.DataBlock!;
            rigs.Add(id, native);
            var exporter = new GltfModelExporter(loader) { ExportAnimations = true, SatelliteImages = false, ProgressReporter = new Progress<string>() };
            exporter.AnimationFilter.Add("__mesh_and_bind_pose_only__");
            if (id == "arms") exporter.MeshFilter.Add("viewmodel");
            var gltf = exporter.ReadViewModel(path, native);
            var materialBase = materials.Count;
            foreach (var material in gltf.LogicalMaterials)
            {
                string? Texture(string channelName)
                {
                    var image = material.FindChannel(channelName)?.Texture?.PrimaryImage;
                    if (image is null) return null;
                    string filename = $"{id}-{image.LogicalIndex}.webp";
                    if (!files.ContainsKey(filename))
                    {
                        using var bitmap = SKBitmap.Decode(image.Content.Content.ToArray());
                        float scale = Math.Min(1, 1024f / Math.Max(bitmap.Width, bitmap.Height));
                        using var resized = bitmap.Resize(new SKImageInfo(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale))),
                            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                        using var encoded = resized.Encode(SKEncodedImageFormat.Webp, 92);
                        files.Add(filename, encoded.ToArray());
                    }
                    return filename;
                }
                var channel = material.FindChannel("BaseColor");
                var color = channel is { } c ? (Vector4)c.Parameters.Single(p => p.ValueType == typeof(Vector4)).Value : Vector4.One;
                materials.Add(new { color = new[] { color.X, color.Y, color.Z, color.W },
                    colorMap = Texture("BaseColor"), normalMap = Texture("Normal"), ormMap = Texture("MetallicRoughness"),
                    occlusionMap = Texture("Occlusion"), name = material.Name, transparent = material.Alpha == SharpGLTF.Schema2.AlphaMode.BLEND,
                    additive = material.Extras?["vmat"]?["IntParams"]?["F_ADDITIVE_BLEND"]?.Deserialize<int>() == 1,
                    opacity = material.Extras?["vmat"]?["FloatParams"]?["g_flOpacityScale"]?.Deserialize<float>() ?? 1f });
            }
            var meshes = new List<MeshInfo>();
            foreach (var node in gltf.LogicalNodes.Where(n => n.Mesh is not null))
            {
                var skin = node.Skin ?? throw new InvalidDataException($"Missing skin: {path}");
                var remap = Enumerable.Range(0, skin.JointsCount).Select(i => native.Skeleton.GetBoneIndex(skin.GetJoint(i).Joint.Name)).ToArray();
                if (remap.Any(i => i < 0)) throw new InvalidDataException($"Unknown mesh bone: {path}");
                foreach (var mesh in node.Mesh!.Primitives)
                {
                    var positions = mesh.GetVertexAccessor("POSITION").AsVector3Array();
                    var normals = mesh.GetVertexAccessor("NORMAL").AsVector3Array();
                    var tangents = mesh.GetVertexAccessor("TANGENT")?.AsVector4Array();
                    var uvs = mesh.GetVertexAccessor("TEXCOORD_0").AsVector2Array();
                    var joints = mesh.GetVertexAccessor("JOINTS_0").AsVector4Array();
                    var weights = mesh.GetVertexAccessor("WEIGHTS_0").AsVector4Array();
                    int offset = checked((int)geometry.Position);
                    for (int i = 0; i < positions.Count; i++)
                    {
                        Write(writer, Vector3.Transform(positions[i], GltfToSource));
                        Write(writer, Vector3.Normalize(Vector3.TransformNormal(normals[i], GltfToSource)));
                        writer.Write(uvs[i].X); writer.Write(uvs[i].Y);
                        var t = tangents?[i] ?? new Vector4(1, 0, 0, 1);
                        Write(writer, Vector3.Normalize(Vector3.TransformNormal(new(t.X, t.Y, t.Z), GltfToSource))); writer.Write(t.W);
                        foreach (float j in new[] { joints[i].X, joints[i].Y, joints[i].Z, joints[i].W }) writer.Write((float)remap[(int)j]);
                        Write(writer, weights[i]);
                    }
                    var indices = mesh.GetIndices().ToArray();
                    int indexOffset = checked((int)geometry.Position);
                    foreach (uint index in indices) writer.Write(index);
                    meshes.Add(new(offset, indexOffset, indices.Length, positions.Count, materialBase + mesh.Material!.LogicalIndex));
                }
            }
            models.Add(id, new(native.Skeleton.Bones.Length, meshes.ToArray(), path));
            if (meshes.Count == 0) throw new InvalidDataException($"Missing viewmodel mesh: {path}");
        }
        Model("arms", "agents/models/shared/arms/glove_sporty/glove_sporty.vmdl_c");
        var kinds = new Dictionary<string, (string Folder, string Suffix, string Model)> {
            ["smoke"] = ("smokegrenade", "smoke", "smokegrenade"), ["flash"] = ("flashbang", "flashbang", "flashbang"),
            ["he"] = ("hegrenade", "hegrenade", "hegrenade"), ["molotov"] = ("molotov", "molotov", "molotov") };
        var animations = new Dictionary<string, object>();
        foreach (var (kind, definition) in kinds)
        {
            Model(kind, $"weapons/models/grenade/{definition.Folder}/weapon_{definition.Model}.vmdl_c");
            var arms = rigs["arms"].Skeleton; var weapon = rigs[kind].Skeleton;
            var inverseArms = BindInverses(arms); var inverseWeapon = BindInverses(weapon);
            using var poses = new MemoryStream(); using var poseWriter = new BinaryWriter(poses);
            var clips = new Dictionary<string, object>(); int start = 0;
            foreach (var action in Actions)
            {
                string path = $"animation/anims/viewmodel/grenade/grenade_{definition.Folder}/{action}_{definition.Suffix}.vnmclip_c";
                using var resource = loader.LoadFile(path) ?? throw new FileNotFoundException(path);
                var clip = (AnimationClip)resource.DataBlock!;
                if (clip.IsAdditive || clip.SecondaryAnimations.Length != 1) throw new InvalidDataException($"Unexpected viewmodel clip: {path}");
                var secondary = clip.SecondaryAnimations[0];
                var skeleton = Skeleton.FromSkeletonResource(loader, clip.SkeletonName)!;
                var weaponSkeleton = Skeleton.FromSkeletonResource(loader, secondary.SkeletonName)!;
                var armMap = new SkeletonRetargeter(arms, skeleton); var weaponMap = new SkeletonRetargeter(weapon, weaponSkeleton);
                var frame = new Frame(skeleton, []); var weaponFrame = new Frame(weaponSkeleton, []);
                var armWorld = new Matrix4x4[arms.Bones.Length]; var weaponWorld = new Matrix4x4[weapon.Bones.Length];
                var sourceWorld = new Matrix4x4[skeleton.Bones.Length];
                int attach = skeleton.GetBoneIndex("wpn");
                if (attach < 0 || secondary.NumFrames != clip.NumFrames) throw new InvalidDataException($"Invalid weapon attachment: {path}");
                for (int f = 0; f < clip.NumFrames; f++)
                {
                    clip.ReadFrame(f, frame.Bones); secondary.ReadFrame(f, weaponFrame.Bones);
                    armMap.Retarget(frame, armWorld); weaponMap.Retarget(weaponFrame, weaponWorld);
                    skeleton.ComputeWorldPose(frame, sourceWorld);
                    for (int b = 0; b < armWorld.Length; b++) Write(poseWriter, inverseArms[b] * armWorld[b]);
                    for (int b = 0; b < weaponWorld.Length; b++) Write(poseWriter, inverseWeapon[b] * weaponWorld[b] * sourceWorld[attach]);
                }
                var events = clip.Events.Select(e => new { e.ClassName, e.StartTime, e.Duration,
                    id = e is NmIDEvent id ? id.ID : e is NmLegacyEvent legacy ? legacy.AnimEventClassName : e is NmSoundEvent sound ? sound.Name : e is NmParticleEvent particle ? particle.ParticleSystemName : "",
                    attachment = e is NmParticleEvent effect ? effect.AttachmentPoint0 : null,
                    data = e.Data.ToString() }).ToArray();
                clips.Add(action, new { start, frames = clip.NumFrames, duration = clip.Duration, events, source = path }); start += clip.NumFrames;
            }
            files.Add(kind + ".bin", poses.ToArray());
            animations.Add(kind, new { bones = arms.Bones.Length + weapon.Bones.Length, frames = start, clips });
        }
        files.Add("mesh.bin", geometry.ToArray());
        files.Add("manifest.json", JsonSerializer.SerializeToUtf8Bytes(new { models, materials, animations }, Json));
        return files;
    }
    static Matrix4x4[] BindInverses(Skeleton skeleton)
    {
        var result = new Matrix4x4[skeleton.Bones.Length];
        foreach (var root in skeleton.Roots) Skeleton.ComputeWorldSubtree(root, Matrix4x4.Identity, null, result);
        return result.Select(Inverse).ToArray();
    }
    static Matrix4x4 Inverse(Matrix4x4 matrix) => Matrix4x4.Invert(matrix, out var inverse) ? inverse : throw new InvalidDataException("Non-invertible bind pose");
    static void Write(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    static void Write(BinaryWriter w, Vector4 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }
    static void Write(BinaryWriter w, Matrix4x4 m) => w.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref m, 1)));
    sealed record ModelInfo(int Bones, MeshInfo[] Meshes, string Source);
    sealed record MeshInfo(int Offset, int IndexOffset, int Count, int Vertices, int Material);
}
