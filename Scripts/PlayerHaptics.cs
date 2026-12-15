using Godot;

/// <summary>
/// Owns all gamepad vibration. One continuous level (wall-run, pole climb) is recomputed from the live
/// move state every physics tick and mixed with short one-shot pulses by taking the per-motor maximum.
/// Every send is a short lease that expires on its own, so a scene reload, pause, or freed node can never
/// leave the pad vibrating and nothing has to call stop on exit.
/// Weak = high-frequency motor (crisp ticks), Strong = low-frequency motor (heavy thuds).
/// </summary>
public partial class PlayerHaptics : Node
{
    public readonly record struct Rumble(float Weak, float Strong, float Seconds);

    #region Presets
    public static readonly Rumble Jump = new(0.35f, 0.15f, 0.07f);
    public static readonly Rumble Dash = new(0.55f, 0.30f, 0.12f);
    public static readonly Rumble Dive = new(0.45f, 0.35f, 0.11f);
    public static readonly Rumble DiveBonk = new(0.75f, 0.90f, 0.18f);
    public static readonly Rumble DiveRoll = new(0.32f, 0.28f, 0.18f);
    public static readonly Rumble WallLatch = new(0.38f, 0.22f, 0.06f);
    public static readonly Rumble WallJump = new(0.50f, 0.40f, 0.10f);
    public static readonly Rumble Grab = new(0.35f, 0.25f, 0.08f);
    public static readonly Rumble CardThrow = new(0.32f, 0.00f, 0.045f);
    public static readonly Rumble CardHit = new(0.60f, 0.22f, 0.07f);
    public static readonly Rumble EnemyKill = new(0.45f, 0.75f, 0.18f);
    public static readonly Rumble VoidFall = new(0.25f, 0.85f, 0.25f);
    private static readonly Rumble LightLanding = new(0.22f, 0.18f, 0.06f);
    #endregion

    private const float LeaseSeconds = 0.15f;
    // Godot silently drops magnitudes outside 0..1, and resending imperceptible changes is wasted work.
    private const float Step = 1f / 32f;
    private const float MinStickForDevice = 0.5f;

    // Landing speeds in m/s. A flat full jump lands at JumpVelocity (10), so "heavy" must start above that.
    private const float SilentLandingSpeed = 2.5f;
    private const float HeavyLandingSpeed = 11.5f;
    private const float MaxLandingSpeed = 22.0f;
    private const float MinPoleSpeed = 0.5f;

    // Static: the pad in use and the live instance outlive a scene reload and are reached from projectiles.
    private static PlayerHaptics s_current;
    private static int s_device = -1; // Last pad that produced input; -1 while the player is on keyboard/mouse.

    /// <summary>0 turns vibration off.</summary>
    [Export(PropertyHint.Range, "0,1,0.05")] public float Intensity = 1f;

    /// <summary>Last mixed output, also readable by headless tests with no pad attached.</summary>
    public float LastWeak { get; private set; }
    public float LastStrong { get; private set; }

    private readonly Rumble[] _pulses = new Rumble[4];
    private PlayerController _player;
    private bool _wallRunning;
    private bool _poleClimbing;
    private bool _wasOnFloor = true; // No landing pulse on the spawn tick.
    private float _lastVelocityY;
    private float _sentWeak;
    private float _sentStrong;
    private float _sinceSend;

    public static void Play(Rumble rumble) => s_current?.Pulse(rumble.Weak, rumble.Strong, rumble.Seconds);

    /// <summary>For events that free this node in the same call (scene reload), where a queued pulse would never be sent.</summary>
    public static void PlayNow(Rumble rumble)
    {
        if (s_current == null || s_device < 0) return;
        Input.StartJoyVibration(s_device, s_current.Scale(rumble.Weak), s_current.Scale(rumble.Strong), rumble.Seconds);
    }

    public void Pulse(float weak, float strong, float seconds)
    {
        int slot = 0; // Overwrite the pulse closest to expiry.
        for (int i = 1; i < _pulses.Length; i++)
        {
            if (_pulses[i].Seconds < _pulses[slot].Seconds) slot = i;
        }
        _pulses[slot] = new Rumble(weak, strong, seconds);
    }

    public override void _EnterTree() => s_current = this;

    public override void _ExitTree()
    {
        if (s_current == this) s_current = null;
    }

    public override void _Ready()
    {
        _player = GetParent<PlayerController>();
        _player.MoveStateChanged += OnMoveStateChanged;
        _player.CardThrown += OnCardThrown;
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventJoypadButton
            || (@event is InputEventJoypadMotion motion && Mathf.Abs(motion.AxisValue) > MinStickForDevice))
        {
            s_device = @event.Device;
        }
        else if (@event is InputEventKey or InputEventMouseButton)
        {
            s_device = -1;
        }
    }

    private void OnCardThrown() => Play(CardThrow);

    private void OnMoveStateChanged(string stateName)
    {
        _wallRunning = stateName == "WallRun";
        _poleClimbing = stateName == "PoleClimb";

        switch (stateName)
        {
            case "Jump": Play(Jump); break;
            case "Dash": Play(Dash); break;
            case "Dive": Play(Dive); break;
            case "DiveRoll": Play(DiveRoll); break;
            case "WallRun": Play(WallLatch); break;
            case "LedgeGrab":
            case "PoleClimb": Play(Grab); break;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        // Runs after PlayerController._PhysicsProcess (parent first), so this is post-move state.
        float dt = (float)delta;
        Vector3 velocity = _player.Velocity;

        bool onFloor = _player.IsOnFloor();
        if (onFloor && !_wasOnFloor)
        {
            // MoveAndSlide already zeroed Velocity.Y; last tick's value is the impact speed.
            PulseLanding(-_lastVelocityY);
        }
        _wasOnFloor = onFloor;
        _lastVelocityY = velocity.Y;

        float weak = 0f;
        float strong = 0f;
        if (_wallRunning)
        {
            float speed = new Vector2(velocity.X, velocity.Z).Length();
            if (speed >= _player.WalkSpeed)
            {
                float t = Mathf.Min(1f, speed / _player.WallRunSpeed);
                weak = Mathf.Lerp(0.08f, 0.26f, t);
                strong = Mathf.Lerp(0.04f, 0.14f, t);
            }
        }
        else if (_poleClimbing)
        {
            float speed = velocity.Length();
            if (speed >= MinPoleSpeed)
            {
                float t = Mathf.Min(1f, speed / _player.RunSpeed);
                weak = Mathf.Lerp(0.08f, 0.22f, t);
                strong = Mathf.Lerp(0.05f, 0.15f, t);
            }
        }

        for (int i = 0; i < _pulses.Length; i++)
        {
            if (_pulses[i].Seconds <= 0f) continue;

            weak = Mathf.Max(weak, _pulses[i].Weak);
            strong = Mathf.Max(strong, _pulses[i].Strong);
            _pulses[i] = _pulses[i] with { Seconds = _pulses[i].Seconds - dt };
        }

        LastWeak = weak = Scale(weak);
        LastStrong = strong = Scale(strong);
        Send(weak, strong, dt);
    }

    private void PulseLanding(float impactSpeed)
    {
        if (impactSpeed < SilentLandingSpeed) return;

        if (impactSpeed <= HeavyLandingSpeed)
        {
            Play(LightLanding);
            return;
        }

        float t = Mathf.Min(1f, (impactSpeed - HeavyLandingSpeed) / (MaxLandingSpeed - HeavyLandingSpeed));
        Pulse(Mathf.Lerp(0.25f, 0.55f, t), Mathf.Lerp(0.40f, 0.95f, t), Mathf.Lerp(0.10f, 0.22f, t));
    }

    private void Send(float weak, float strong, float dt)
    {
        _sinceSend += dt;
        if (s_device < 0) return;

        bool silent = weak == 0f && strong == 0f;
        bool unchanged = weak == _sentWeak && strong == _sentStrong;
        // Renew an unchanged level at half the lease so it never lapses; silence needs no renewal.
        if (unchanged && (silent || _sinceSend < LeaseSeconds * 0.5f)) return;

        if (silent)
        {
            Input.StopJoyVibration(s_device);
        }
        else
        {
            Input.StartJoyVibration(s_device, weak, strong, LeaseSeconds);
        }

        _sentWeak = weak;
        _sentStrong = strong;
        _sinceSend = 0f;
    }

    private float Scale(float value) => Mathf.Round(Mathf.Clamp(value * Intensity, 0f, 1f) / Step) * Step;
}
