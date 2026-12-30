using System.Numerics;
using ValveResourceFormat.IO;
using ValveResourceFormat.ResourceTypes;
using ValveResourceFormat.Serialization.KeyValues;
using ValveResourceFormat.Utils;

namespace Cs2Grenades;

internal sealed record MapEntitySource(string[] MeshNames, Matrix4x4 Transform, bool Enabled);

// The glTF scene includes hidden entity variants. Match by mesh and transform so
// hiding one instance of a prop never removes other instances of the same model.
static class VisualEntities
{
    internal static bool SameTransform(Matrix4x4 a, Matrix4x4 b)
    {
        for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
                if (MathF.Abs(a[row, column] - b[row, column]) > (row == 3 ? .02f : .0001f))
                    return false;
        return true;
    }

    internal static MapEntitySource[] ReadSources(GameFileLoader loader, string map)
    {
        using var resource = loader.LoadFile($"maps/{map}/world.vwrld_c") ?? throw new FileNotFoundException(map);
        var sources = new List<MapEntitySource>();
        foreach (var name in ((World)resource.DataBlock!).GetEntityLumpNames())
        {
            using var lumpFile = loader.LoadFileCompiled(name) ?? throw new FileNotFoundException(name);
            var lump = (EntityLump)lumpFile.DataBlock!;
            foreach (var (entity, parent, _) in EntityLumpTraversal.EnumerateEntities(lump, loader, Matrix4x4.Identity))
            {
                var modelName = entity.GetStringProperty("model");
                if (string.IsNullOrEmpty(modelName)) continue;
                using var file = loader.LoadFileCompiled(modelName) ?? throw new FileNotFoundException(modelName);
                var model = (Model)file.DataBlock!;
                bool enabled = !entity.GetBooleanProperty("startdisabled") && !entity.GetBooleanProperty("start_disabled")
                    && entity.GetBooleanProperty("enabled", true);
                var transform = EntityTransformHelper.ToTransformationMatrix(entity) * parent;
                var skin = entity.GetStringProperty("skin");
                if (skin is "0" or "default") skin = null;
                var lod = model.LodInfo.LowestLevel;
                var meshNames = model.GetEmbeddedMeshesForLod(lod)
                    .Select(m => Path.GetFileNameWithoutExtension(modelName) + "." + m.Name)
                    .Concat(model.GetReferenceMeshNamesForLod(lod).Select(m => Path.GetFileNameWithoutExtension(m.MeshName)))
                    .Select(n => skin is null ? n : n + "." + skin).ToArray();
                sources.Add(new(meshNames, transform, enabled));
            }
        }
        return sources.ToArray();
    }
}
