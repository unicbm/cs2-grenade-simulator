using System.Numerics;
using System.Text.Json;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed partial class BotService
{
    // Owned by the same gate as the arena. A new map invalidates every old player pose.
    readonly Dictionary<Guid, PracticeSession> sessions = new();
    sealed record PracticeInput(Guid Id, int Sequence, float[]? Start, bool Crouch, PracticeCommand[] Commands);
    sealed record PracticeCommand(float Yaw, float Pitch, int Forward, int Side, bool Jump,
        bool Duck, bool Walk, float? Release, string? Kind);
    readonly record struct Pose(Vector3 Feet, Vector3 Velocity, float Height, float Pitch, float Yaw, bool Ducked);

    sealed class PracticeSession(PracticeMotor body)
    {
        public PracticeMotor Body => body;
        public int Sequence, Tick;
        public double Latch = double.NegativeInfinity;
        public Pose? Stash;
        public PracticeCommand? Pending;
        public float Pitch, Yaw;
        public long Updated = Environment.TickCount64;
    }

    static NadeKind Kind(string? kind) => kind switch
    {
        "smoke" => NadeKind.Smoke, "he" => NadeKind.He, "flash" => NadeKind.Flash,
        "molotov" => NadeKind.Molotov, _ => throw new ArgumentException("Invalid grenade.")
    };

    byte[] Practice(PracticeInput input)
    {
        if (input.Commands is not { Length: <= 12 } || input.Commands.Any(c =>
            c == null || c.Forward is < -1 or > 1 || c.Side is < -1 or > 1 || !float.IsFinite(c.Yaw)
            || !float.IsFinite(c.Pitch) || Math.Abs(c.Pitch)>90 || c.Release is not (null or 0 or .5f or 1)))
            throw new ArgumentException("Invalid movement input.");
        foreach (var c in input.Commands)
            if (c.Release.HasValue) _ = Kind(c.Kind);

        Guid id = input.Id;
        if (input.Start is [var x,var y,var z] && input.Sequence == 0)
        {
            var p = new Vector3(x,y,z);
            if (!SolveRequest.Finite(p) || p.LengthSquared()>65536f*65536f ||
                !arena!.TryPawnGround(p, input.Crouch, out var feet))
                throw new ArgumentException("Choose a walkable surface with room to stand or crouch.");
            if (sessions.Count >= 8) sessions.Remove(sessions.MinBy(e => e.Value.Updated).Key);
            id = Guid.NewGuid();
            sessions.Add(id, new(new PracticeMotor(arena, feet, input.Crouch)));
        }
        if (!sessions.TryGetValue(id,out var session) || input.Sequence != session.Sequence)
            throw new ArgumentException("Restart first person mode.");
        var m = session.Body;
        Pose Current() => new(m.Feet, m.Velocity, m.Grounded && m.Crouch is 0 or 1 ? world!.EyeHeight(m.Feet,m.Ducked) : 64-18*m.Crouch, session.Pitch, session.Yaw, m.Ducked);
        object? shot = null;
        foreach (var cmd in input.Commands)
        {
            var prev = Current();
            bool grounded = m.Grounded;
            m.Tick(cmd.Yaw,cmd.Forward,cmd.Side,cmd.Jump,cmd.Duck,cmd.Walk);
            session.Pitch = cmd.Pitch;
            session.Yaw = cmd.Yaw;
            var now = Current();
            if (grounded && !m.Grounded && m.Velocity.Z>0 && cmd.Jump)
            {
                session.Latch = session.Tick + .1 / GrenadePhysics.TickInterval;
                session.Stash = null;
            }
            session.Tick++;
            // Original workbench jump throws sample the moving body 100 ms after takeoff.
            // Early releases wait for that sample. It is retained for another 200 ms.
            if (session.Latch > session.Tick-1 && session.Latch <= session.Tick)
            {
                float f = (float)(session.Latch-session.Tick+1);
                var curve = Math.Abs(prev.Velocity.Z-now.Velocity.Z-12.5f)<.01f
                    ? GrenadePhysics.TickInterval*.5f*12.5f*f*(1-f) : 0;
                session.Stash = new(Vector3.Lerp(prev.Feet,now.Feet,f)+Vector3.UnitZ*curve,
                    Vector3.Lerp(prev.Velocity,now.Velocity,f),float.Lerp(prev.Height,now.Height,f),
                    float.Lerp(prev.Pitch,now.Pitch,f), prev.Yaw+MathF.IEEERemainder(now.Yaw-prev.Yaw,360)*f, now.Ducked);
            }
            if (cmd.Release.HasValue) session.Pending ??= cmd;
            if (session.Pending is { } release && session.Tick >= session.Latch)
            {
                var launch = session.Stash is { } stash && (session.Tick-session.Latch)*GrenadePhysics.TickInterval<=.2
                    ? stash : now;
                shot = PracticeThrow.Launch(world!, settings, Kind(release.Kind), launch.Feet, launch.Velocity,
                    launch.Height, launch.Pitch, launch.Yaw, release.Release!.Value, launch.Ducked);
                session.Pending = null;
            }
        }
        session.Updated = Environment.TickCount64;
        session.Sequence++;
        return JsonSerializer.SerializeToUtf8Bytes(new { id,session.Sequence,session.Tick,feet=XYZ(m.Feet),
            eye=XYZ(m.Feet+Vector3.UnitZ*Current().Height),velocity=XYZ(m.Velocity),m.Grounded,m.Crouch,shot },compact);
    }
}
