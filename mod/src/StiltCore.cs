// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The Mire Stilt (the user's own Meshy models; Mesh2Motion's CC0 bird rig and clips plus PZA's wade, hunt, landing and running start): the rules, pure System.Numerics,
// render-side only, never saved. One to three come to the Swamp near the camera (three at dusk and dawn): each flies in from far off, glides
// down and lands in shallow water, then wades, stands and hunts. A strike splashes; now and then it takes a frog or a froxlotl within beak
// reach (that one is gone, as if eaten). Anyone within FleeRadius makes it take off and fly away; after a few hunts it leaves anyway, and a
// new one comes later somewhere else. Two meshes: the flight one in the air (wings spread), the standing one (wings folded) on the ground;
// they swap inside the take-off and the landing, where both clips meet. 1 unit = 10 cm.
using System.Numerics;

namespace PZA.Wildlife.Meitou;

public static class StiltPreset
{
    /// <summary>How many at once: DayCount, DayCount + Twilight at the height of dusk and dawn (FireflyCore.NightFactor's middle).</summary>
    public const int DayCount = 1, Twilight = 2;
    /// <summary>A landing spot: ground StandMin..StandMax under the water line (10-60 cm of water), within SearchRadius of the camera focus,
    /// at least SpawnClear from everyone; one farther than KeepRadius from the focus leaves (units).</summary>
    public const float StandMin = 1, StandMax = 6, SearchRadius = 350, SpawnClear = 250, KeepRadius = 700;
    /// <summary>Anyone within FleeRadius (15 m) makes it take off.</summary>
    public const float FleeRadius = 150;
    /// <summary>Flight: speed (units/s), where it comes from (units away), how high it cruises over the water line, how fast it climbs away
    /// (units/s) and for how long (s), how fast it turns in the air (rad/s).</summary>
    public const float FlySpeed = 90, ArriveFrom = 900, Cruise = 120, AirTurn = 1.2f;
    /// <summary>The flight after a take-off (0.15.0, user: "it has no actual flight path so it doesn't take to the sky"), as the carrion birds'
    /// flee (WildCore): a steep climb away from the threat (ClimbUp of up for every 1 of away, at ClimbSpeed x FlySpeed, turning at most
    /// ClimbTurn rad/s) to ClimbTopMin..ClimbTopMax over the ground (30-45 m) or for at most ClimbLongest s; then it circles CircleMin..CircleMax s
    /// on a circle of CircleRadiusMin..CircleRadiusMax beyond the threat, turning at most CircleTurn rad/s; then, LandAgain of the time, it
    /// glides down to new shallows clear of people (at least LandAgainFrom away), else it flies off, climbing gently (LeaveUp), and is gone
    /// once LeaveFar from the camera's focus (250 m) or after LeaveLongest s.</summary>
    public const float ClimbUp = 0.9f, ClimbSpeed = 1.15f, ClimbTurn = 2.0f, ClimbTopMin = 300, ClimbTopMax = 450, ClimbLongest = 9;
    public const float CircleMin = 12, CircleMax = 25, CircleRadiusMin = 350, CircleRadiusMax = 600, CircleTurn = 1.0f;
    public const float LandAgain = 0.5f, LandAgainFrom = 400, LeaveUp = 0.15f, LeaveFar = 2500, LeaveLongest = 45;
    /// <summary>The drawn bird banks into its turns (BankGain rad per rad/s of turn, at most BankMax), easing at BankEase per s, and pitches
    /// with its climb (PitchGain of the climb angle).</summary>
    public const float BankGain = 0.7f, BankMax = 0.55f, BankEase = 4, PitchGain = 0.8f;
    /// <summary>The landing (0.18.0, posed after a crane): it brakes from FlySpeed to LandRunSpeed (units/s) by the time its feet touch,
    /// LandTouch s in, then runs that out to a stop in LandRun s. The baked landing plants its feet by the same law (crane.py land_travel).</summary>
    public const float LandTouch = 1.45f, LandRun = 1.10f, LandRunSpeed = 9;
    /// <summary>In the air its body keeps at least AirClear over the ground under it (units; a hill on the way in or out).</summary>
    public const float AirClear = 5;
    /// <summary>Wing beats on the way in: flapping for the first FlapFirst s, then a burst of FlapBurst s every FlapEvery s (else gliding).</summary>
    public const float FlapFirst = 1.6f, FlapEvery = 5, FlapBurst = 1.1f;
    /// <summary>On the ground: idle IdleMin..IdleMax s, wade WadeMin..WadeMax s (both to the nearest half idle and whole stride), turning at most GroundTurn rad/s.</summary>
    public const float IdleMin = 2, IdleMax = 5, WadeMin = 3, WadeMax = 8, GroundTurn = 1.0f;
    /// <summary>Where in its stride a wade starts and ends (0.18.0): the frame nearest the plain stance, so the feet don't jump there.</summary>
    public const float WadeFrom = 0.95f;
    /// <summary>The strike lands StrikeAt s into the hunt clip; its beak reaches BeakAhead units ahead of the feet, BeakReach around it
    /// (units, at scale 1); CatchChance of a strike takes the prey in reach.</summary>
    public const float StrikeAt = 2.9f, BeakAhead = 10, BeakReach = 13, CatchChance = 0.3f;
    /// <summary>Hunts before it leaves on its own; seconds before a new one comes after one left.</summary>
    public const int HuntsMin = 2, HuntsMax = 5;
    public const float ReturnMin = 25, ReturnMax = 60;
    /// <summary>Its scale (2.1 m standing at 1).</summary>
    public const float ScaleMin = 0.92f, ScaleMax = 1.08f;
    public const int SplashQueue = 16;
}

/// <summary>The baked clips' timing (StiltAsset), with defaults that match the shipped bake for the check. Ground (standing mesh): idle,
/// wade, hunt, the take-off's head, the landing's tail. Air (flight mesh): the take-off's tail, flap, glide, the landing's head. The lows
/// are the lowest point of a clip (units over the origin), which make the air meet the ground at the swaps.</summary>
public sealed record StiltClips(
    float IdleSeconds = 4f, int IdleFrames = 48, float WadeSeconds = 3.4f, int WadeFrames = 51, float WadeSpeed = 3.74f,
    float HuntSeconds = 5.4f, int HuntFrames = 81, float TakeoffHeadSeconds = 0.25f, int TakeoffHeadFrames = 5,
    float LandTailSeconds = 0.4f, int LandTailFrames = 8,
    float TakeoffTailSeconds = 2.05f, int TakeoffTailFrames = 49, float FlapSeconds = 0.54f, int FlapFrames = 10,
    float GlideSeconds = 0.54f, int GlideFrames = 10, float LandHeadSeconds = 3.2f, int LandHeadFrames = 77,
    float LandLow = 40.97f, float GlideLow = 40.74f, float FlapLow = 40.7f, float TakeoffEndLow = 17.69f)
{
    public float LandSeconds => LandHeadSeconds + LandTailSeconds;
    public float TakeoffSeconds => TakeoffHeadSeconds + TakeoffTailSeconds;
}

public enum StiltState { Away = 1, Arrive = 2, Land = 3, Idle = 4, Wade = 5, Hunt = 6, TakeOff = 7, Leave = 8, Climb = 9, Circle = 10 }

/// <summary>Mesh 0 = standing (clips 0 idle, 1 wade, 2 hunt, 3 take-off head, 4 landing tail), 1 = flight (0 take-off tail, 1 flap,
/// 2 glide, 3 landing head).</summary>
/// <summary>Pitch and Roll are the drawn bird's climb and bank (radians, CreateFromYawPitchRoll's).</summary>
public readonly record struct StiltDraw(long Id, Vector3 Position, float Yaw, float Scale, int Mesh, int Clip, int Frame, float Pitch = 0, float Roll = 0);

public sealed class StiltCore
{
    public sealed class Stilt
    {
        public long Id;
        public StiltState State;
        public Vector3 Pos, Spot, From, Forward = Vector3.UnitZ, Centre, Away;
        public float Yaw, WantYaw, Scale, Clock, Timer, Anim, Ground, Speed, Top, Radius, Pitch, Roll;
        public int HuntsLeft;
        public bool Struck;
    }

    readonly object _lock = new();
    readonly List<Stilt> _all = [];
    readonly List<Vector3> _splashes = [];
    StiltDraw[] _snapshot = [];
    readonly Random _random;
    long _nextId = 820_000_000L;

    public StiltCore(int seed = 20261127) => _random = new Random(seed);

    public bool Enabled { get; set; } = true;
    public float WaterLevel { get; set; } = 100;
    public StiltClips Clips { get; set; } = new();
    public Action<string>? Count;
    /// <summary>A strike that catches: takes one frog or froxlotl within the radius of the point (true = one was taken).</summary>
    public Func<Vector3, float, bool>? Prey;
    public IReadOnlyList<Stilt> All { get { lock (_lock) return [.. _all]; } }
    public int ActiveCount { get { lock (_lock) return _all.Count(s => s.State != StiltState.Away); } }
    public StiltDraw[] Snapshot() { lock (_lock) return _snapshot; }

    public List<Vector3> TakeSplashes()
    {
        lock (_lock)
        {
            var taken = new List<Vector3>(_splashes);
            _splashes.Clear();
            return taken;
        }
    }

    /// <summary>How many at this hour: DayCount, up to DayCount + Twilight at dusk and dawn.</summary>
    public static int Wanted(double gameHours)
    {
        float n = FireflyCore.NightFactor(gameHours);
        float twilight = 4 * n * (1 - n);
        return (int)MathF.Round(StiltPreset.DayCount + StiltPreset.Twilight * twilight);
    }

    public void Step(float dt, Vector3 focus, double gameHours, bool inSwamp, Func<float, float, float>? ground, IReadOnlyList<Vector3> people)
    {
        dt = float.IsFinite(dt) && dt > 0 ? Math.Min(dt, 0.25f) : 0;
        lock (_lock)
        {
            if (!Enabled || !inSwamp || !WildCore.Finite(focus) || ground is null)
            {
                if (_all.Count > 0) Count?.Invoke("stilt.cleared");
                _all.Clear();
                _snapshot = [];
                return;
            }
            int want = Wanted(gameHours);
            // only birds that are away leave the list: one in sight finishes its visit
            for (int i = _all.Count - 1; i >= 0 && _all.Count > want; i--)
                if (_all[i].State == StiltState.Away) _all.RemoveAt(i);
            while (_all.Count < want) _all.Add(new Stilt { Id = _nextId++, State = StiltState.Away, Timer = Range(0, 6) });
            foreach (var s in _all) StepOne(s, dt, focus, ground, people);
            _snapshot = [.. _all.Where(s => s.State != StiltState.Away).Select(Draw)];
        }
    }

    #region Drawing

    /// <summary>The frame at <paramref name="time"/> into a clip: looping, or held on its last frame (0 for bad input).</summary>
    public static int Frame(float time, float seconds, int frames, bool loop)
    {
        if (frames <= 0 || !float.IsFinite(time) || !float.IsFinite(seconds) || seconds <= 0) return 0;
        double u = time / seconds;
        if (loop) u -= Math.Floor(u);
        return Math.Clamp((int)(u * frames), 0, frames - 1);
    }

    /// <summary>Flapping or gliding on the way in (by the clock since it set off).</summary>
    public static bool Flapping(float clock) =>
        clock < StiltPreset.FlapFirst || (clock - StiltPreset.FlapFirst) % StiltPreset.FlapEvery < StiltPreset.FlapBurst;

    StiltDraw Draw(Stilt s)
    {
        var c = Clips;
        (int mesh, int clip, int frame) = s.State switch
        {
            StiltState.Arrive => Flapping(s.Clock) ? (1, 1, Frame(s.Anim, c.FlapSeconds, c.FlapFrames, true)) : (1, 2, Frame(s.Anim, c.GlideSeconds, c.GlideFrames, true)),
            StiltState.Climb => (1, 1, Frame(s.Anim, c.FlapSeconds, c.FlapFrames, true)),
            StiltState.Circle or StiltState.Leave => Flapping(s.Clock) ? (1, 1, Frame(s.Anim, c.FlapSeconds, c.FlapFrames, true)) : (1, 2, Frame(s.Anim, c.GlideSeconds, c.GlideFrames, true)),
            StiltState.Land => s.Clock < c.LandHeadSeconds
                ? (1, 3, Frame(s.Clock, c.LandHeadSeconds, c.LandHeadFrames, false))
                : (0, 4, Frame(s.Clock - c.LandHeadSeconds, c.LandTailSeconds, c.LandTailFrames, false)),
            StiltState.TakeOff => s.Clock < c.TakeoffHeadSeconds
                ? (0, 3, Frame(s.Clock, c.TakeoffHeadSeconds, c.TakeoffHeadFrames, false))
                : (1, 0, Frame(s.Clock - c.TakeoffHeadSeconds, c.TakeoffTailSeconds, c.TakeoffTailFrames, false)),
            StiltState.Wade => (0, 1, Frame(s.Anim, c.WadeSeconds, c.WadeFrames, true)),
            StiltState.Hunt => (0, 2, Frame(s.Clock, c.HuntSeconds, c.HuntFrames, false)),
            _ => (0, 0, Frame(s.Anim, c.IdleSeconds, c.IdleFrames, true)),
        };
        bool air = s.State is StiltState.Climb or StiltState.Circle or StiltState.Leave or StiltState.Arrive;
        return new StiltDraw(s.Id, s.Pos, s.Yaw, s.Scale, mesh, clip, frame, air ? s.Pitch : 0, air ? s.Roll : 0);
    }

    #endregion

    #region The visit

    void StepOne(Stilt s, float dt, Vector3 focus, Func<float, float, float> ground, IReadOnlyList<Vector3> people)
    {
        s.Clock += dt;
        s.Anim += dt;
        if (s.Anim > 3600) s.Anim -= 3600;
        bool onGround = s.State is StiltState.Idle or StiltState.Wade or StiltState.Hunt or StiltState.Land;
        if (onGround && (Scared(s, people) || Flat(s.Pos - focus).LengthSquared() > StiltPreset.KeepRadius * StiltPreset.KeepRadius))
        {
            StartTakeOff(s, people);
            return;
        }
        switch (s.State)
        {
            case StiltState.Away:
                s.Timer -= dt;
                if (s.Timer <= 0) TryArrive(s, focus, ground, people);
                return;
            case StiltState.Arrive: ArriveStep(s, dt, ground); return;
            case StiltState.Land: LandStep(s); break;
            case StiltState.Idle: IdleStep(s, dt); break;
            case StiltState.Wade: WadeStep(s, dt, ground); break;
            case StiltState.Hunt: HuntStep(s); break;
            case StiltState.TakeOff: TakeOffStep(s, dt, ground); return;
            case StiltState.Climb: ClimbStep(s, dt, ground); return;
            case StiltState.Circle: CircleStep(s, dt, focus, ground, people); return;
            case StiltState.Leave: LeaveStep(s, dt, focus, ground); return;
        }
        // a step on the ground can carry it into someone's reach (a wade, the end of a landing): it goes at once, not a frame later
        if (s.State is StiltState.Idle or StiltState.Wade or StiltState.Hunt or StiltState.Land && Scared(s, people))
            StartTakeOff(s, people);
    }

    /// <summary>A shallow spot near the camera, clear of people; it sets off from ArriveFrom away, high over the water.</summary>
    void TryArrive(Stilt s, Vector3 focus, Func<float, float, float> ground, IReadOnlyList<Vector3> people)
    {
        for (int tries = 0; tries < 24; tries++)
        {
            float a = Range(0, MathF.Tau), d = MathF.Sqrt(Range(0, 1)) * StiltPreset.SearchRadius;
            var p = new Vector3(focus.X + MathF.Cos(a) * d, 0, focus.Z + MathF.Sin(a) * d);
            float g = Safe(ground, p.X, p.Z);
            if (!Shallow(g)) continue;
            p.Y = g;
            if (Near(p, people, StiltPreset.SpawnClear)) continue;
            float from = Range(0, MathF.Tau);
            s.Spot = p;
            s.Ground = g;
            s.Scale = Range(StiltPreset.ScaleMin, StiltPreset.ScaleMax);
            s.From = new Vector3(p.X + MathF.Sin(from) * StiltPreset.ArriveFrom, WaterLevel + StiltPreset.Cruise, p.Z + MathF.Cos(from) * StiltPreset.ArriveFrom);
            s.Pos = s.From;
            s.Yaw = MathF.Atan2(p.X - s.From.X, p.Z - s.From.Z);
            s.WantYaw = s.Yaw;
            s.State = StiltState.Arrive;
            s.Clock = 0;
            s.Anim = Range(0, 5);
            s.HuntsLeft = _random.Next(StiltPreset.HuntsMin, StiltPreset.HuntsMax + 1);
            ClearGround(s, ground);     // it sets off over whatever is there (a hill higher than the cruise)
            Count?.Invoke("stilt.arrive");
            return;
        }
        s.Timer = Range(2, 5);
        Count?.Invoke("stilt.no_shallows");
    }

    /// <summary>Where the landing starts: LandReach short of the spot along the way in (it covers that in the landing, slowing to a stop).</summary>
    static float LandReach(Stilt s) => LandTravel(float.MaxValue) * s.Scale;

    /// <summary>How far a landing has come after t s (units at scale 1): braking evenly to the touch, then running out evenly to a stop.</summary>
    public static float LandTravel(float t)
    {
        if (!(t > 0)) return 0;
        float air = MathF.Min(t, StiltPreset.LandTouch), run = Math.Clamp(t - StiltPreset.LandTouch, 0, StiltPreset.LandRun);
        return StiltPreset.FlySpeed * air - (StiltPreset.FlySpeed - StiltPreset.LandRunSpeed) * air * air / (2 * StiltPreset.LandTouch)
               + StiltPreset.LandRunSpeed * (run - run * run / (2 * StiltPreset.LandRun));
    }

    /// <summary>Straight in at FlySpeed, coming down from the cruise to the landing's own start height (the clips meet there).</summary>
    void ArriveStep(Stilt s, float dt, Func<float, float, float> ground)
    {
        var flat = Flat(s.Spot - s.Pos);
        float left = flat.Length() - LandReach(s);
        float total = MathF.Max(1, Flat(s.Spot - s.From).Length() - LandReach(s));
        if (left <= 0.05f)          // within half a centimetre: a step of exactly what is left leaves a float's sliver, forever (0.15.0 fix)
        {
            s.From = s.Pos;
            s.State = StiltState.Land;
            s.Clock = 0;
            Count?.Invoke("stilt.land");
            return;
        }
        var dir = flat / MathF.Max(flat.Length(), 1e-3f);
        float was = s.Yaw;
        s.Yaw += Math.Clamp(Wrap(MathF.Atan2(dir.X, dir.Z) - s.Yaw), -2.5f * dt, 2.5f * dt);
        Attitude(s, dt, was, 0);
        float step = MathF.Min(StiltPreset.FlySpeed * s.Scale * dt, left);
        s.Pos += dir * step;
        float u = Math.Clamp(1 - (left - step) / total, 0, 1);
        float high = s.From.Y;                                                  // the cruise, or where it left its circle
        float meet = s.Ground + (Clips.LandLow - Clips.GlideLow) * s.Scale;     // the landing's first frame sits where the glide's would
        s.Pos.Y = high + (meet - high) * WingPreset.Smooth(u);
        ClearGround(s, ground);
    }

    /// <summary>The body's lowest point (the origin plus the flight clips' lowest body point) at least AirClear over the ground under it.</summary>
    void ClearGround(Stilt s, Func<float, float, float> ground)
    {
        float g = Safe(ground, s.Pos.X, s.Pos.Z);
        if (!float.IsFinite(g)) return;
        float floor = g + StiltPreset.AirClear - AirLow * s.Scale;
        if (s.Pos.Y < floor)
        {
            s.Pos.Y = floor;
            Count?.Invoke("stilt.air_clear");
        }
    }

    /// <summary>The flight clips' lowest body point over the origin (the lower of the flap's and the glide's).</summary>
    public float AirLow => MathF.Min(Clips.GlideLow, Clips.FlapLow);

    /// <summary>The landing clip plays (its own fall from the air); the bird brakes, touches and runs out to a stop on the spot; the standing mesh takes over for
    /// the clip's last part (Draw).</summary>
    void LandStep(Stilt s)
    {
        float ease = LandTravel(s.Clock) / LandTravel(float.MaxValue);
        s.Pos = new Vector3(s.From.X + (s.Spot.X - s.From.X) * ease, s.Ground, s.From.Z + (s.Spot.Z - s.From.Z) * ease);
        if (s.Clock >= MathF.Max(Clips.LandSeconds, StiltPreset.LandTouch + StiltPreset.LandRun)) ToIdle(s);
    }

    void ToIdle(Stilt s)
    {
        s.State = StiltState.Idle;
        s.Clock = 0;
        s.Anim = 0;
        s.Timer = Whole(Range(StiltPreset.IdleMin, StiltPreset.IdleMax), Clips.IdleSeconds / 2);
    }

    /// <summary>The time to the nearest whole number of parts (at least one); as it is when a part is not a positive number.</summary>
    static float Whole(float seconds, float part) => part > 0.05f && float.IsFinite(part) ? MathF.Max(1, MathF.Round(seconds / part)) * part : seconds;

    /// <summary>Stands; then wades, or hunts (half and half), or leaves once its hunts are done.</summary>
    void IdleStep(Stilt s, float dt)
    {
        s.Timer -= dt;
        if (s.Timer > 0) return;
        if (s.HuntsLeft <= 0)
        {
            StartTakeOff(s, []);
            Count?.Invoke("stilt.done");
            return;
        }
        s.Clock = 0;
        s.Struck = false;
        if (_random.NextDouble() < 0.5)
        {
            s.State = StiltState.Wade;
            s.Timer = Whole(Range(StiltPreset.WadeMin, StiltPreset.WadeMax), Clips.WadeSeconds);
            s.Anim = StiltPreset.WadeFrom * Clips.WadeSeconds;
            s.WantYaw = s.Yaw + Range(-1.2f, 1.2f);
            Count?.Invoke("stilt.wade");
        }
        else
        {
            s.State = StiltState.Hunt;
            s.HuntsLeft--;
            Count?.Invoke("stilt.hunt");
        }
    }

    /// <summary>Wades at the wade's own ground speed (its feet don't slide), easing round; it never steps out of the shallows: at the edge
    /// it turns instead.</summary>
    void WadeStep(Stilt s, float dt, Func<float, float, float> ground)
    {
        s.Yaw += Math.Clamp(Wrap(s.WantYaw - s.Yaw), -StiltPreset.GroundTurn * dt, StiltPreset.GroundTurn * dt);
        var dir = new Vector3(MathF.Sin(s.Yaw), 0, MathF.Cos(s.Yaw));
        var next = s.Pos + dir * Clips.WadeSpeed * s.Scale * dt;
        float g = Safe(ground, next.X, next.Z);
        if (Shallow(g)) s.Pos = new Vector3(next.X, g, next.Z);
        else
        {
            s.WantYaw = s.Yaw + MathF.PI * 0.6f;
            Count?.Invoke("stilt.wade_edge");
        }
        s.Ground = s.Pos.Y;
        s.Timer -= dt;
        if (s.Timer <= 0) ToIdle(s);
    }

    /// <summary>The hunt clip once through; at StrikeAt the beak hits the water ahead (a splash) and CatchChance of the time takes the prey
    /// within reach.</summary>
    void HuntStep(Stilt s)
    {
        if (!s.Struck && s.Clock >= StiltPreset.StrikeAt)
        {
            s.Struck = true;
            var beak = Beak(s);
            if (_splashes.Count < StiltPreset.SplashQueue) _splashes.Add(new Vector3(beak.X, WaterLevel, beak.Z));
            else Count?.Invoke("stilt.splash_dropped");
            Count?.Invoke("stilt.strike");
            if (_random.NextDouble() < StiltPreset.CatchChance && Prey is { } prey && prey(beak, StiltPreset.BeakReach * s.Scale))
                Count?.Invoke("stilt.catch");
        }
        if (s.Clock >= Clips.HuntSeconds) ToIdle(s);
    }

    /// <summary>Where the beak strikes: BeakAhead in front of the feet, at the water line.</summary>
    public static Vector3 Beak(Stilt s) =>
        new(s.Pos.X + MathF.Sin(s.Yaw) * StiltPreset.BeakAhead * s.Scale, s.Pos.Y, s.Pos.Z + MathF.Cos(s.Yaw) * StiltPreset.BeakAhead * s.Scale);

    void StartTakeOff(Stilt s, IReadOnlyList<Vector3> people)
    {
        // it climbs away from the nearest person (or on along its heading)
        float best = float.PositiveInfinity;
        s.WantYaw = s.Yaw;
        foreach (var q in people)
        {
            if (!WildCore.Finite(q)) continue;
            float d = Flat(q - s.Pos).LengthSquared();
            if (d < best && d > 1e-4f) (best, s.WantYaw) = (d, MathF.Atan2(s.Pos.X - q.X, s.Pos.Z - q.Z));
        }
        s.Away = new Vector3(MathF.Sin(s.WantYaw), 0, MathF.Cos(s.WantYaw));
        s.From = s.Pos;
        s.State = StiltState.TakeOff;
        s.Clock = 0;
        Count?.Invoke("stilt.takeoff");
    }

    /// <summary>The take-off clip plays (its own rise); the bird turns away from the threat as it goes (it never takes off toward them) and
    /// gathers speed along its heading.</summary>
    void TakeOffStep(Stilt s, float dt, Func<float, float, float> ground)
    {
        s.Yaw += Math.Clamp(Wrap(s.WantYaw - s.Yaw), -3 * dt, 3 * dt);
        float t = s.Clock, total = Clips.TakeoffSeconds;
        float v = StiltPreset.FlySpeed * 0.6f * s.Scale / MathF.Max(total, 1e-3f);    // accelerating to 60% of its flight speed
        float step = v * MathF.Min(t, total) * dt;
        s.Pos += new Vector3(MathF.Sin(s.Yaw) * step, 0, MathF.Cos(s.Yaw) * step);
        if (t < total) return;
        s.Pos.Y = s.From.Y + (Clips.TakeoffEndLow - Clips.FlapLow) * s.Scale;     // the flap's frame sits where the take-off ended
        s.Forward = new Vector3(MathF.Sin(s.Yaw), 0, MathF.Cos(s.Yaw));
        s.Speed = StiltPreset.FlySpeed * 0.6f * s.Scale;
        s.Top = Range(StiltPreset.ClimbTopMin, StiltPreset.ClimbTopMax);
        ClearGround(s, ground);     // a hill where the take-off ended
        s.State = StiltState.Climb;
        s.Clock = 0;
        Count?.Invoke("stilt.climb");
    }

    /// <summary>A steep climb away from the threat (the carrion birds' flee): its heading turned toward away + up, faster and faster, until it
    /// is Top over the ground (or after ClimbLongest s); then it circles.</summary>
    void ClimbStep(Stilt s, float dt, Func<float, float, float> ground)
    {
        float top = StiltPreset.FlySpeed * StiltPreset.ClimbSpeed * s.Scale;
        s.Speed = MathF.Min(top, s.Speed + top / 1.2f * dt);
        Fly(s, dt, s.Away + Vector3.UnitY * StiltPreset.ClimbUp, StiltPreset.ClimbTurn, ground);
        if (Height(s, ground) < s.Top && s.Clock < StiltPreset.ClimbLongest) return;
        // the circle lies beyond the threat: its centre a radius further along the way it fled
        s.Radius = Range(StiltPreset.CircleRadiusMin, StiltPreset.CircleRadiusMax) * s.Scale;
        s.Centre = new Vector3(s.Pos.X + s.Away.X * s.Radius, 0, s.Pos.Z + s.Away.Z * s.Radius);
        s.Timer = Range(StiltPreset.CircleMin, StiltPreset.CircleMax);
        s.State = StiltState.Circle;
        s.Clock = 0;
        Count?.Invoke("stilt.circle");
    }

    /// <summary>Circles high (the carrion birds' gather): steered onto the circle at its height over the centre's ground; when its time is up
    /// it lands again somewhere clear (LandAgain of the time) or leaves.</summary>
    void CircleStep(Stilt s, float dt, Vector3 focus, Func<float, float, float> ground, IReadOnlyList<Vector3> people)
    {
        var rel = Flat(s.Pos - s.Centre);
        float theta = MathF.Atan2(rel.Z, rel.X) + 0.35f;
        var aim = s.Centre + new Vector3(MathF.Cos(theta), 0, MathF.Sin(theta)) * s.Radius;
        float g = Safe(ground, s.Centre.X, s.Centre.Z);
        aim.Y = MathF.Max(float.IsFinite(g) ? g : WaterLevel, WaterLevel) + s.Top;
        s.Speed += (StiltPreset.FlySpeed * s.Scale - s.Speed) * MathF.Min(1, dt);
        Fly(s, dt, aim - s.Pos, StiltPreset.CircleTurn, ground);
        s.Timer -= dt;
        if (s.Timer > 0) return;
        if (_random.NextDouble() < StiltPreset.LandAgain && TryLandAgain(s, focus, ground, people)) return;
        s.State = StiltState.Leave;
        s.Clock = 0;
        Count?.Invoke("stilt.leave");
    }

    /// <summary>New shallows near the camera, clear of people and at least LandAgainFrom from where it is: it glides there (Arrive) from its
    /// circle's height.</summary>
    bool TryLandAgain(Stilt s, Vector3 focus, Func<float, float, float> ground, IReadOnlyList<Vector3> people)
    {
        for (int tries = 0; tries < 24; tries++)
        {
            float a = Range(0, MathF.Tau), d = MathF.Sqrt(Range(0, 1)) * StiltPreset.SearchRadius;
            var p = new Vector3(focus.X + MathF.Cos(a) * d, 0, focus.Z + MathF.Sin(a) * d);
            float g = Safe(ground, p.X, p.Z);
            if (!Shallow(g) || Flat(p - s.Pos).Length() < StiltPreset.LandAgainFrom) continue;
            p.Y = g;
            if (Near(p, people, StiltPreset.SpawnClear)) continue;
            s.Spot = p;
            s.Ground = g;
            s.From = s.Pos;
            s.State = StiltState.Arrive;
            s.Clock = StiltPreset.FlapFirst;            // it glides in (it is already up to speed)
            s.HuntsLeft = _random.Next(StiltPreset.HuntsMin, StiltPreset.HuntsMax + 1);
            Count?.Invoke("stilt.land_again");
            return true;
        }
        return false;
    }

    /// <summary>Flies off along its heading, climbing gently; gone once LeaveFar from the focus (or after LeaveLongest s).</summary>
    void LeaveStep(Stilt s, float dt, Vector3 focus, Func<float, float, float> ground)
    {
        var out_ = Flat(s.Pos - focus);
        if (out_.LengthSquared() < 1) out_ = Flat(s.Forward);
        s.Speed += (StiltPreset.FlySpeed * 1.2f * s.Scale - s.Speed) * MathF.Min(1, dt);
        Fly(s, dt, WildCore.Unit(out_, Vector3.UnitZ) + Vector3.UnitY * StiltPreset.LeaveUp, StiltPreset.AirTurn, ground);
        if (Flat(s.Pos - focus).Length() < StiltPreset.LeaveFar && s.Clock < StiltPreset.LeaveLongest) return;
        s.State = StiltState.Away;
        s.Timer = Range(StiltPreset.ReturnMin, StiltPreset.ReturnMax);
        s.Clock = 0;
        Count?.Invoke("stilt.away");
    }

    /// <summary>One step of free flight: the heading turned toward <paramref name="want"/> (at most <paramref name="turn"/> rad/s, WildCore.Turn),
    /// moved along it at its speed, kept clear of the ground; the drawn yaw, bank and pitch follow.</summary>
    void Fly(Stilt s, float dt, Vector3 want, float turn, Func<float, float, float> ground)
    {
        s.Forward = WildCore.Turn(s.Forward, want, turn * dt);
        s.Pos += s.Forward * (s.Speed * dt);
        ClearGround(s, ground);
        float was = s.Yaw;
        if (new Vector2(s.Forward.X, s.Forward.Z).LengthSquared() > 1e-6f) s.Yaw = MathF.Atan2(s.Forward.X, s.Forward.Z);
        Attitude(s, dt, was, MathF.Asin(Math.Clamp(s.Forward.Y, -1, 1)));
    }

    /// <summary>The drawn bank (into the turn: its yaw rate times BankGain, at most BankMax, eased) and pitch (nose up by PitchGain of the climb angle).</summary>
    static void Attitude(Stilt s, float dt, float wasYaw, float climb)
    {
        if (dt <= 0) return;
        float rate = Wrap(s.Yaw - wasYaw) / dt;
        float want = Math.Clamp(-StiltPreset.BankGain * rate, -StiltPreset.BankMax, StiltPreset.BankMax);
        float k = MathF.Min(1, StiltPreset.BankEase * dt);
        s.Roll += (want - s.Roll) * k;
        s.Pitch += (-StiltPreset.PitchGain * climb - s.Pitch) * k;
    }

    /// <summary>Its body's height over the ground (or the water) under it.</summary>
    float Height(Stilt s, Func<float, float, float> ground)
    {
        float g = Safe(ground, s.Pos.X, s.Pos.Z);
        return s.Pos.Y + AirLow * s.Scale - MathF.Max(float.IsFinite(g) ? g : WaterLevel, WaterLevel);
    }

    #endregion

    #region Maths

    /// <summary>Ground under the water line by StandMin..StandMax (finite).</summary>
    public bool Shallow(float g) => float.IsFinite(g) && g <= WaterLevel - StiltPreset.StandMin && g >= WaterLevel - StiltPreset.StandMax;

    /// <summary>Someone within FleeRadius (flat) of it: it takes off.</summary>
    static bool Scared(Stilt s, IReadOnlyList<Vector3> people) => Near(s.Pos, people, StiltPreset.FleeRadius);

    static bool Near(Vector3 p, IReadOnlyList<Vector3> people, float radius)
    {
        float r2 = radius * radius;
        foreach (var q in people)
            if (WildCore.Finite(q) && Flat(q - p).LengthSquared() < r2) return true;
        return false;
    }

    static float Safe(Func<float, float, float> ground, float x, float z)
    {
        try { return ground(x, z); }
        catch { return float.NaN; }
    }

    static float Wrap(float a)
    {
        if (!float.IsFinite(a)) return 0;
        a %= MathF.Tau;
        return a > MathF.PI ? a - MathF.Tau : a < -MathF.PI ? a + MathF.Tau : a;
    }

    static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
    float Range(float min, float max) => min + (float)_random.NextDouble() * (max - min);

    #endregion
}
