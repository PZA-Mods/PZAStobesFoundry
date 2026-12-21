// Stobe's Foundry by PZA: Building Collapse Slice B — display-side BepuPhysics 2.4.0 progressive pre-fractured collapse.
// Author: PZA. Licence: GPLv3 or later.
// Strictly display-side only (host frame thread, zero World.StateHash impact):
//   - Spawns a 14-chunk pre-fractured Small Shack / Stormhouse shell (4 lower walls, 4 upper walls, 4 roof slabs, 2 beams)
//     held by breakable Weld constraints (Bepu TankDemo pattern) over a static ground plane at the building's base.
//   - Directional blast overpressure breaks struck-side welds immediately so the hit wall caves in first; adjacent walls and
//     roof slabs lose support 0.15-0.55 s later, crash down, collide with ground & each other, and settle onto the ruin mesh.
//   - Budget-capped to MaxActive (3) simultaneous collapses (<= 42 rigid bodies total), auto-sleeping once settled.
using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using BepuUtilities.Memory;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public sealed class BepuCollapseSim : IDisposable
{
    public const int MaxActive = 3;
    public const float ChunkLifeSeconds = 36f;

    struct NarrowPhaseCallbacks : INarrowPhaseCallbacks
    {
        public void Initialize(Simulation simulation) { }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin)
            => a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB) => true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties pairMaterial)
            where TManifold : unmanaged, IContactManifold<TManifold>
        {
            pairMaterial.FrictionCoefficient = 0.85f;
            pairMaterial.MaximumRecoveryVelocity = 12f;
            pairMaterial.SpringSettings = new SpringSettings(30f, 1f);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB, ref ConvexContactManifold manifold) => true;

        public void Dispose() { }
    }

    struct PoseIntegratorCallbacks : IPoseIntegratorCallbacks
    {
        public AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
        public bool AllowSubstepsForUnconstrainedBodies => false;
        public bool IntegrateVelocityForKinematics => false;

        Vector3Wide _gravityDt;
        Vector<float> _linearDamp, _angularDamp;

        public void Initialize(Simulation simulation) { }

        public void PrepareForIntegration(float dt)
        {
            // Kenshi world units: 10 u = 1 m -> gravity ~ -98.1 u/s^2
            _gravityDt = Vector3Wide.Broadcast(new Vector3(0f, -98.1f * dt, 0f));
            _linearDamp = new Vector<float>(MathF.Pow(0.88f, dt));
            _angularDamp = new Vector<float>(MathF.Pow(0.75f, dt));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia,
            Vector<int> integrationMask, int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
        {
            velocity.Linear = (velocity.Linear + _gravityDt) * _linearDamp;
            velocity.Angular *= _angularDamp;
        }
    }

    sealed class Chunk
    {
        public BodyHandle Body;
        public TypedIndex Shape;
        public Vector3 Size;         // full box dimensions (u)
        public float ReleaseDelay;   // progressive constraint break time (s)
        public bool Released;
        public Vector3 BlastImpulse, SpinImpulse;
        public float PrevVelY;
        public bool Impacted;
        public bool Heavy;           // roof / beam chunks emit stronger dust + ActiveRagdoll impulse on impact
    }

    sealed class WeldLink
    {
        public ConstraintHandle Handle;
        public float BreakAt;
        public bool Broken;
    }

    sealed class ActiveCollapse
    {
        public Vector3 BasePos;
        public double Born;
        public StaticHandle Floor;
        public TypedIndex FloorShape;
        public List<Chunk> Chunks = [];
        public List<WeldLink> Welds = [];
    }

    BufferPool? _pool;
    Simulation? _sim;
    readonly List<ActiveCollapse> _active = [];
    bool _failed;

    void EnsureSim()
    {
        if (_sim is not null || _failed) return;
        try
        {
            _pool = new BufferPool();
            _sim = Simulation.Create(_pool, new NarrowPhaseCallbacks(), new PoseIntegratorCallbacks(), new SolveDescription(4, 1));
        }
        catch (Exception e)
        {
            _failed = true;
            Log.Line("collapse.bepu: unavailable (" + e.GetType().Name + ": " + e.Message + ")");
        }
    }

    /// <summary>Spawns a 14-chunk pre-fractured building shell held by breakable Weld constraints at <paramref name="at"/>.</summary>
    public void Spawn(Vector3 at, Vector3 blastDir, long seq, double now)
    {
        if (!AirMath.Ok(at)) return;
        EnsureSim();
        if (_sim is null) return;

        while (_active.Count >= MaxActive) RemoveAt(0);

        var dir = blastDir.LengthSquared() > 0.01f ? Vector3.Normalize(new Vector3(blastDir.X, 0f, blastDir.Z)) : Vector3.UnitZ;
        uint seed = (uint)(seq * 2654435761L) ^ (uint)BitConverter.SingleToInt32Bits(at.X);
        float yaw = Hash01(seed) * MathF.Tau;
        var buildRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);

        // Static ground slab right under the building footprint so chunks collide, tumble, and settle on the ruin
        var floorBox = new Box(320f, 8f, 320f);
        var floorShape = _sim.Shapes.Add(floorBox);
        var floorHandle = _sim.Statics.Add(new StaticDescription(new Vector3(at.X, at.Y - 4f, at.Z), floorShape));

        var col = new ActiveCollapse { BasePos = at, Born = now, Floor = floorHandle, FloorShape = floorShape };

        // 14 interlocking pre-fractured chunks (Small Shack / Stormhouse archetype):
        //   0..3:  4 lower wall panels
        //   4..7:  4 upper wall panels
        //   8..11: 4 sloped roof slabs
        //   12..13: 2 structural ridge/cross beams
        var specs = new (Vector3 LocalPos, Vector3 Size, float Mass, bool Heavy, float BaseDelay)[]
        {
            // Lower walls
            (new( 0f,  9f,  26f), new(34f, 18f,  7f), 14f, false, 0.00f),
            (new( 0f,  9f, -26f), new(34f, 18f,  7f), 14f, false, 0.00f),
            (new( 26f, 9f,   0f), new( 7f, 18f, 34f), 14f, false, 0.00f),
            (new(-26f, 9f,   0f), new( 7f, 18f, 34f), 14f, false, 0.00f),
            // Upper walls
            (new( 0f, 26f,  25f), new(32f, 15f,  6.5f), 11f, false, 0.14f),
            (new( 0f, 26f, -25f), new(32f, 15f,  6.5f), 11f, false, 0.14f),
            (new( 25f,26f,   0f), new( 6.5f,15f, 32f), 11f, false, 0.14f),
            (new(-25f,26f,   0f), new( 6.5f,15f, 32f), 11f, false, 0.14f),
            // Roof slabs
            (new( 14f, 37f,  14f), new(24f, 4.5f, 24f), 16f, true, 0.30f),
            (new(-14f, 37f,  14f), new(24f, 4.5f, 24f), 16f, true, 0.34f),
            (new( 14f, 37f, -14f), new(24f, 4.5f, 24f), 16f, true, 0.38f),
            (new(-14f, 37f, -14f), new(24f, 4.5f, 24f), 16f, true, 0.44f),
            // Ridge beams
            (new( 0f, 35f,  0f),  new(42f, 4.5f, 5.5f), 12f, true, 0.24f),
            (new( 0f, 39f,  0f),  new( 5.5f, 4.5f, 42f), 12f, true, 0.28f),
        };

        for (int i = 0; i < specs.Length; i++)
        {
            var sp = specs[i];
            var worldOff = Vector3.Transform(sp.LocalPos, buildRot);
            var pos = at + worldOff;
            var box = new Box(sp.Size.X, sp.Size.Y, sp.Size.Z);
            var shapeIdx = _sim.Shapes.Add(box);
            var inertia = box.ComputeInertia(sp.Mass);
            var desc = BodyDescription.CreateDynamic(new RigidPose(pos, buildRot), inertia, new CollidableDescription(shapeIdx, 0.5f), 0.15f);
            var handle = _sim.Bodies.Add(desc);

            // Struck-side chunks release first; far-side and roof chunks trail behind for progressive cave-in!
            var flatOff = new Vector3(worldOff.X, 0f, worldOff.Z);
            float align = flatOff.LengthSquared() > 1f ? Vector3.Dot(Vector3.Normalize(flatOff), dir) : 0f;
            float delay = MathF.Max(0f, sp.BaseDelay + (align + 1f) * 0.11f);

            uint hi = seed ^ (uint)(i * 3571 + 29);
            var radial = flatOff.LengthSquared() > 1f ? Vector3.Normalize(flatOff) : dir;
            float pushMag = (sp.Heavy ? 42f : 65f) + Hash01(hi) * 38f;
            var blastImp = (dir * 0.65f + radial * 0.35f + new Vector3(0f, sp.Heavy ? 0.18f : 0.42f, 0f)) * pushMag;
            var spinImp = new Vector3(Hash01(hi ^ 11u) - 0.5f, Hash01(hi ^ 23u) - 0.5f, Hash01(hi ^ 37u) - 0.5f) * 4.5f;

            col.Chunks.Add(new Chunk
            {
                Body = handle, Shape = shapeIdx, Size = sp.Size,
                ReleaseDelay = delay, BlastImpulse = blastImp, SpinImpulse = spinImp, Heavy = sp.Heavy,
            });
        }

        // Breakable Weld constraints linking lower->upper walls and upper walls->roof slabs (Bepu TankDemo pattern)
        (int A, int B)[] pairs = [(0, 4), (1, 5), (2, 6), (3, 7), (4, 8), (4, 9), (5, 10), (5, 11), (8, 12), (10, 12), (9, 13), (11, 13)];
        foreach (var (aIdx, bIdx) in pairs)
        {
            var ca = col.Chunks[aIdx];
            var cb = col.Chunks[bIdx];
            var pa = _sim.Bodies[ca.Body].Pose;
            var pb = _sim.Bodies[cb.Body].Pose;
            var localOff = Vector3.Transform(pb.Position - pa.Position, Quaternion.Conjugate(pa.Orientation));
            var weld = new Weld { LocalOffset = localOff, LocalOrientation = Quaternion.Identity, SpringSettings = new SpringSettings(20f, 1f) };
            var ch = _sim.Solver.Add(ca.Body, cb.Body, in weld);
            col.Welds.Add(new WeldLink { Handle = ch, BreakAt = MathF.Min(ca.ReleaseDelay, cb.ReleaseDelay) });
        }

        _active.Add(col);
        Counters.Add("collapse.bepu_spawn");
    }

    /// <summary>Steps the display-side BepuPhysics 2.4.0 simulation, breaks progressive welds, draws chunks, and reports heavy ground impacts.</summary>
    public void StepAndDraw(ModContext context, float dt, double now, Action<Vector3, float, float, bool>? onHeavyImpact)
    {
        if (_sim is null || _active.Count == 0) return;

        // Expire old collapses cleanly
        for (int i = _active.Count - 1; i >= 0; i--)
            if (now - _active[i].Born > ChunkLifeSeconds) RemoveAt(i);
        if (_active.Count == 0) return;

        // Break progressive constraints & apply directional blast impulses on schedule
        foreach (var col in _active)
        {
            float age = (float)(now - col.Born);
            foreach (var w in col.Welds)
            {
                if (!w.Broken && age >= w.BreakAt)
                {
                    w.Broken = true;
                    _sim.Solver.Remove(w.Handle);
                }
            }
            foreach (var ch in col.Chunks)
            {
                if (!ch.Released && age >= ch.ReleaseDelay)
                {
                    ch.Released = true;
                    var b = _sim.Bodies[ch.Body];
                    b.Awake = true;
                    b.Velocity.Linear += ch.BlastImpulse;
                    b.Velocity.Angular += ch.SpinImpulse;
                }
            }
        }

        // Fixed-clamped timestep (stable even on low-FPS frames or slow-mo)
        float stepDt = Math.Clamp(dt, 0.004f, 1f / 30f);
        _sim.Timestep(stepDt);

        var meshes = new List<ModMesh>(_active.Count * 14);
        foreach (var col in _active)
        {
            foreach (var ch in col.Chunks)
            {
                var b = _sim.Bodies[ch.Body];
                var pose = b.Pose;
                float vy = b.Velocity.Linear.Y;

                // Detect heavy chunk ground slam -> cascading dust puff + Slice C ActiveRagdoll impulse!
                if (!ch.Impacted && ch.Released && ch.PrevVelY < -35f && vy > -15f && pose.Position.Y < col.BasePos.Y + 18f)
                {
                    ch.Impacted = true;
                    string dust = context.GroundEffect(pose.Position) ?? "Dustkick01";
                    context.PlayEffect(dust, EffectAnchor.At(pose.Position).Sized(ch.Heavy ? 2.2f : 1.4f), 0.9f);
                    if (ch.Heavy)
                        onHeavyImpact?.Invoke(pose.Position, 85f, 0.75f, true);
                }
                ch.PrevVelY = vy;

                // Jagged architectural masonry meshes (1x1x1 u normalized -> scale 1:1 to each slab's exact Bepu box dimensions)
                var m = Matrix4x4.CreateScale(ch.Size.X, ch.Size.Y, ch.Size.Z) * Matrix4x4.CreateFromQuaternion(pose.Orientation) * Matrix4x4.CreateTranslation(pose.Position);
                string meshName = ch.Heavy ? "pza_rubble_slab.mesh"
                    : (ch.Body.Value & 1) == 0 ? "pza_rubble_wall.mesh" : "pza_rubble_corner.mesh";
                meshes.Add(new ModMesh(meshName, m));
            }
        }

        if (meshes.Count > 0)
            context.Meshes.Draw("collapse.chunks", meshes);
    }

    void RemoveAt(int idx)
    {
        if (_sim is null) return;
        var col = _active[idx];
        foreach (var w in col.Welds)
            if (!w.Broken) _sim.Solver.Remove(w.Handle);
        foreach (var ch in col.Chunks)
        {
            _sim.Bodies.Remove(ch.Body);
            _sim.Shapes.Remove(ch.Shape);
        }
        _sim.Statics.Remove(col.Floor);
        _sim.Shapes.Remove(col.FloorShape);
        _active.RemoveAt(idx);
    }

    public void Clear()
    {
        while (_active.Count > 0) RemoveAt(_active.Count - 1);
    }

    public void Dispose()
    {
        Clear();
        _sim?.Dispose();
        _pool?.Clear();
        _sim = null;
        _pool = null;
    }

    static float Hash01(uint x)
    {
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return (x & 0xFFFFFFu) / (float)0x1000000u;
    }
}
