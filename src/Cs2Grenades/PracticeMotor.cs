// Static-world movement adapted from ValveResourceFormat's PlayerMovement
// (MIT, see Geometry/VRF-LICENSE) with the practice stance and jump profile.
using System.Numerics;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

internal sealed class PracticeMotor
{
    const float Dt = 1f / 64, Gravity = 800, RunSpeed = 245, Step = 18, Skin = .03125f;
    const float Walkable = .7f;
    readonly Source2MapArena arena;
    float duckSpeed = 8;
    bool lastJump, lastDuck;

    public Vector3 Feet { get; private set; }
    public Vector3 Velocity { get; private set; }
    public bool Grounded { get; private set; }
    public bool Ducked { get; private set; }
    public float Crouch { get; private set; }

    public PracticeMotor(Source2MapArena arena, Vector3 feet, bool crouch = false)
    {
        this.arena = arena;
        if (!SolveRequest.Finite(feet) || !arena.TryPawnGround(feet, crouch, out var ground))
            throw new ArgumentException("Choose a walkable surface with room to stand or crouch.");
        Feet = ground;
        Grounded = true;
        lastDuck = Ducked = crouch;
        Crouch = crouch ? 1 : 0;
    }

    // Forward and right are relative to view yaw, not world axes. One call is one game tick.
    public void Tick(float yaw, float forward, float side, bool jump, bool crouch, bool walk)
    {
        if (!float.IsFinite(yaw) || !float.IsFinite(forward) || !float.IsFinite(side)
            || Math.Abs(forward) > 1 || Math.Abs(side) > 1)
            throw new ArgumentException("Invalid movement input.");
        BlendStance(crouch);
        var (sin, cos) = MathF.SinCos(yaw * (MathF.PI / 180));
        var wish = new Vector3(forward * cos + side * sin, forward * sin - side * cos, 0);
        float length = wish.Length();
        if (length > 0) wish /= length;
        float limit = RunSpeed * (1 - .66f * Crouch) * (walk && !crouch ? .52f : 1);
        float wishSpeed = Math.Min(length * RunSpeed, limit);

        if (jump && !lastJump && Grounded)
        {
            Grounded = false;
            Velocity = Velocity with { Z = 301.993377f - (crouch ? 0 : Gravity * Dt / 4) };
        }
        lastJump = jump;

        var previous = Velocity;
        if (Grounded)
        {
            Velocity = GroundVelocity(previous, wish, wishSpeed, limit);
            var delta = (previous + Velocity) * (.5f * Dt);
            if (delta.LengthSquared() < 1e-10f) return;
            var flat = Slide(Feet, delta, Velocity);
            if (flat.Blocked)
                flat = TryStep(Feet, delta, Velocity, flat);
            Feet = flat.Position;
            Velocity = flat.Speed with { Z = 0 };
            Grounded = SnapDown(Step + Skin);
        }
        else
        {
            // Competitive air acceleration caps the projection, not the full speed.
            float room = Math.Min(wishSpeed, 30) - Vector3.Dot(Velocity, wish);
            Velocity += wish * Math.Clamp(room, 0, 12 * wishSpeed * Dt);
            Velocity -= Vector3.UnitZ * (Gravity * Dt * .5f);
            var air = Slide(Feet, Velocity * Dt, Velocity);
            Feet = air.Position;
            Velocity = air.Speed;
            Grounded = Velocity.Z <= 0 && SnapDown(2);
            if (Grounded) Velocity = Velocity with { Z = 0 };
            else Velocity = Velocity with { Z = Math.Max(-3500, Velocity.Z - Gravity * Dt * .5f) };
        }
    }

    void BlendStance(bool crouch)
    {
        if (lastDuck != crouch) duckSpeed = Math.Max(1.5f, duckSpeed - 2);
        lastDuck = crouch;
        duckSpeed = Math.Min(8, duckSpeed + 3 * Dt);
        float blend = Grounded ? Math.Clamp(Crouch + (crouch ? .8f : -1) * duckSpeed * Dt, 0, 1)
            : crouch ? 1 : 0;
        bool duckHull = crouch ? Ducked || blend >= 1 : Ducked && blend > .75f;
        if (duckHull != Ducked)
        {
            // Keep the center stationary when changing hull in the air.
            var next = Grounded ? Feet : Feet + Vector3.UnitZ * (duckHull ? 9 : -9);
            if (arena.TracePawn(next, next, duckHull).StartSolid) return;
            Feet = next;
            Ducked = duckHull;
        }
        Crouch = blend;
    }

    static Vector3 GroundVelocity(Vector3 v, Vector3 wish, float wishSpeed, float limit)
    {
        const float friction = 5.2f, stop = 80;
        float speed = v.Length();
        float decay = MathF.Exp(-friction * Dt);
        if (speed > 0)
        {
            float after = speed * decay;
            if (after < stop)
            {
                float linearTime = speed <= stop ? Dt : Dt - MathF.Log(speed / stop) / friction;
                after = Math.Max(0, Math.Min(speed, stop) - stop * friction * linearTime);
            }
            v *= after / speed;
        }
        float room = wishSpeed - Vector3.Dot(v, wish);
        float accel = 5.5f * limit * (speed <= stop ? Dt : (1 - decay) / friction);
        v += wish * Math.Clamp(room, 0, accel);
        // Do not gain speed by rapidly alternating diagonal ground inputs.
        float cap = Math.Max(speed, limit);
        return v.LengthSquared() > cap * cap ? Vector3.Normalize(v) * cap : v;
    }

    readonly record struct Move(Vector3 Position, Vector3 Speed, bool Blocked);

    Move Slide(Vector3 origin, Vector3 delta, Vector3 velocity)
    {
        var p = origin;
        bool blocked = false;
        for (int bump = 0; bump < 4 && delta.LengthSquared() > 1e-8f; bump++)
        {
            var hit = arena.TracePawn(p, p + delta, Ducked);
            if (hit.StartSolid) return new(p, Vector3.Zero, true);
            if (!hit.Hit) return new(p + delta, velocity, blocked);
            blocked = true;
            var normal = hit.Normal;
            var contact = hit.End + normal * Skin;
            if (!arena.TracePawn(contact, contact, Ducked).StartSolid) p = contact;
            delta = Clip(delta, normal) * (1 - hit.Fraction);
            velocity = Clip(velocity, normal);
            if (normal.Z >= Walkable && !Grounded && velocity.Z <= 0)
                return new(p, velocity with { Z = 0 }, true);
        }
        return new(p, velocity, blocked);
    }

    static Vector3 Clip(Vector3 v, Vector3 normal) => v - normal * Math.Min(0, Vector3.Dot(v, normal));

    Move TryStep(Vector3 from, Vector3 delta, Vector3 speed, Move flat)
    {
        var lift = arena.TracePawn(from, from + Vector3.UnitZ * (Step + Skin), Ducked);
        if (lift.StartSolid) return flat;
        var raised = lift.Hit ? lift.End - Vector3.UnitZ * Skin : lift.End;
        if (raised.Z <= from.Z) return flat;
        var across = Slide(raised, delta, speed);
        var down = arena.TracePawn(across.Position, across.Position with { Z = from.Z - 2 }, Ducked);
        if (down.StartSolid || !down.Hit || down.Normal.Z < Walkable || down.End.Z > from.Z + Step)
            return flat;
        var landing = down.End + Vector3.UnitZ * Skin;
        if (Vector3.Dot(landing - flat.Position, delta) <= 0 || arena.TracePawn(landing, landing, Ducked).StartSolid)
            return flat;
        return new(landing, across.Speed, false);
    }

    bool SnapDown(float distance)
    {
        var trace = arena.TracePawn(Feet, Feet - Vector3.UnitZ * distance, Ducked);
        if (trace.StartSolid || !trace.Hit || trace.Normal.Z < Walkable) return false;
        Feet = trace.End + Vector3.UnitZ * Skin;
        return true;
    }
}
