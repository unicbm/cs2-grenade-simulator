using System.Numerics;

namespace Cs2Grenades;

public static class GroundEye
{
    public static float Offset(Vector3 feet, Func<int, int, int, int, float> sample)
    {
        feet = new(MathF.Floor(feet.X * 100) / 100, MathF.Floor(feet.Y * 100) / 100, MathF.Floor(feet.Z * 100) / 100);
        int Grid(float p) => (int)(p - p % 8 - 20) + (p > 0 ? 8 : 0);
        int x0 = Grid(feet.X), y0 = Grid(feet.Y);
        Span<float> heights = stackalloc float[25], areas = stackalloc float[25], connection = stackalloc float[25];
        connection.Clear();
        float low = float.PositiveInfinity, high = float.NegativeInfinity, nearest = float.PositiveInfinity;
        int seed = -1;
        for (int i = 0; i < 25; i++)
        {
            int x = x0 + i / 5 * 8, y = y0 + i % 5 * 8;
            float z = sample(x, y, (int)MathF.Floor(feet.Z + 36), (int)MathF.Floor(feet.Z - 36));
            heights[i] = z;
            float area = MathF.Max(0, MathF.Min(x + 4, feet.X + 16) - MathF.Max(x - 4, feet.X - 16))
                * MathF.Max(0, MathF.Min(y + 4, feet.Y + 16) - MathF.Max(y - 4, feet.Y - 16));
            areas[i] = area;
            if (!float.IsFinite(z) || area <= 0) continue;
            low = MathF.Min(low, z); high = MathF.Max(high, z);
            float distance = Vector3.DistanceSquared(feet, new(x, y, z));
            if (distance < nearest) { nearest = distance; seed = i; }
        }
        if (seed < 0 || feet.Z - high >= 18) return 0;
        bool disconnected = high - low >= 18;
        if (disconnected)
        {
            connection[seed] = MathF.Max(.01f, areas[seed] / 64);
            Span<int> queue = stackalloc int[25]; int head = 0, tail = 1; queue[0] = seed;
            while (head < tail)
            {
                int i = queue[head++];
                foreach (int delta in new ReadOnlySpan<int>([-1, 1, -5, 5]))
                {
                    int j = i + delta;
                    if (j < 0 || j >= 25 || Math.Abs(delta) == 1 && i / 5 != j / 5 || connection[j] > 0
                        || !float.IsFinite(heights[j]) || areas[j] <= 0 || MathF.Abs(heights[i] - heights[j]) >= 18) continue;
                    connection[j] = MathF.Min(connection[i], MathF.Max(.01f, MathF.Min(areas[i], areas[j]) / 64));
                    queue[tail++] = j;
                }
            }
        }
        float weighted = 0, weight = 0;
        for (int i = 0; i < 25; i++)
        {
            float z = heights[i];
            if (!float.IsFinite(z) || areas[i] <= 0 || disconnected && connection[i] == 0) continue;
            float upper = 1 - Math.Clamp((z - feet.Z - 18) / 18, 0, 1);
            float lower = Math.Clamp((z - feet.Z + 36) / 18, 0, 1);
            float w = upper * lower; w *= w * areas[i] * (disconnected ? connection[i] : 1);
            weighted += w * z; weight += w;
        }
        return weight > 0 ? Math.Clamp(feet.Z - weighted / weight, 0, 24) : 0;
    }

    public static float Quantize(float height) => (height + 196608f) - 196608f;
}
