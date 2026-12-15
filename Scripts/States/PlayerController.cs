using Godot;

/// <summary>
/// Main player controller using a Dual Finite State Machine architecture.
/// MoveFSM handles locomotion (Idle, Walk, Air, Jump, WallRun, Dash, Dive, DiveRoll, PoleClimb, LedgeGrab).
/// ActionFSM handles upper-body actions (ActionIdle, Attack).
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    #region Constants
    private const float MinHorizontalSpeedThreshold = 0.01f;
    private const float MinDirectionMagnitude = 0.001f;
    private const float InputBufferDuration = 0.12f;
    private const float AnimCrossfadeSeconds = 0.1f;

    private const string MoveFsmPath = "MoveFSM";
    private const string ActionFsmPath = "ActionFSM";

    private static readonly StringName LocomotionBlendPath = "parameters/Locomotion/WalkState/blend_position";
    private static readonly StringName AnimPlaybackPath = "parameters/Locomotion/playback";
    private static readonly StringName AttackOneShotPath = "parameters/AttackShot/request";
    private static readonly StringName AttackOneShotActivePath = "parameters/AttackShot/active";
    private static readonly StringName AnimIdle = "Idle";
    private static readonly StringName AnimWalk = "WalkState";
    private static readonly StringName AnimJump = "Jump";
    private static readonly StringName AnimAir = "Air";
    private static readonly StringName AnimWallRun = "WallRun";
    private static readonly StringName AnimDash = "Dash";
    private static readonly StringName AnimDive = "Dive";
    private static readonly StringName AnimDiveRoll = "DiveRoll";
    private static readonly StringName AnimPoleClimb = "PoleClimb";
    private static readonly StringName AnimLedgeGrab = "LedgeGrab";

    private static readonly StringName[] AnimStateNames =
    {
        AnimIdle, AnimWalk, AnimJump, AnimAir, AnimWallRun,
        AnimDash, AnimDive, AnimDiveRoll, AnimPoleClimb, AnimLedgeGrab
    };
    #endregion

    #region Signals
    [Signal]
    public delegate void MoveStateChangedEventHandler(string stateName);

    [Signal]
    public delegate void ActionStateChangedEventHandler(string stateName);

    [Signal]
    public delegate void CardThrownEventHandler();
    #endregion

    #region Movement Settings
    [ExportGroup("Movement")]
    [Export] public float RunSpeed = 10.0f;
    [Export] public float WalkSpeed = 4.0f;
    [Export] public float VoidRespawnY = -30.0f;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float MoveStickInnerDeadzone = 0.15f;
    [Export(PropertyHint.Range, "0.5,1,0.01")] public float MoveStickOuterDeadzone = 0.92f;
    [Export] public float JumpVelocity = 10.0f;
    [Export] public float Gravity = 10.0f;
    [Export] public float MaxSpeed = 35.0f;
    [Export] public float AirSpeedMultiplier = 0.5f;
    [Export] public float AirAcceleration = 25.0f;
    [Export] public float CoyoteTime = 0.15f;
    #endregion

    #region Wall Run Settings
    [ExportGroup("Wall Run")]
    [Export] public float WallRunGravity = 6.0f;
    [Export] public float WallJumpForce = 8.0f;
    [Export] public float WallRunSpeed = 20.0f;
    [Export] public float WallJumpInputInfluence = 0.5f;
    #endregion

    #region Dash Settings
    [ExportGroup("Dash")]
    [Export] public float DashSpeed = 20.0f;
    [Export] public float DashDuration = 0.2f;
    /// <summary>Cooldown pacing grounded dashes; aerial dives use spatial/landing pacing instead.</summary>
    [Export] public float DashCooldown = 0.35f;
    #endregion

    #region Dive & Roll Settings
    [ExportGroup("Dive & Roll")]
    [Export] public float DiveVerticalSpeed = 10.0f;
    [Export] public float DiveForwardSpeed = 20.0f;
    [Export] public float DiveAirControlStrength = 8.0f;
    [Export] public float MinDiveTimeForRoll = 0.05f;
    [Export] public float DiveRollSpeed = 15.0f;
    [Export] public float DiveRollDuration = 0.25f;
    [Export] public float RollFriction = 2.0f;
    [Export] public float RollControlStrength = 10.0f;
    #endregion

    #region References
    [ExportGroup("References")]
    [Export] public CameraRig CameraRig;
    [Export] public AnimationTree AnimationTree;
    [Export] public float LocomotionBlendSpeed = 8.0f;
    [Export] public bool DebugLogging = false;
    #endregion

    #region Combat
    [ExportGroup("Combat")]
    [Export] public PackedScene CardScene;
    [Export] public Node3D RightHandPos;
    [Export] public Node3D LeftHandPos;
    #endregion

    #region State Machine & Sensors
    private BaseState _currentMoveState;
    private BaseState _currentActionState;
    private AnimationNodeStateMachinePlayback _animPlayback;

    private Vector2 _locomotionBlend = Vector2.Zero;

    private float _jumpBufferTimer;
    private float _dashBufferTimer;
    private float _attackBufferTimer;
    private bool _attackTriggerHeld;

    public CollisionShape3D BodyCollider { get; private set; }
    public ShapeCast3D PoleCheck { get; private set; }
    public RayCast3D RightWall { get; private set; }
    public RayCast3D LeftWall { get; private set; }
    public RayCast3D LedgeWallRay { get; private set; }
    public RayCast3D LedgeTopRay { get; private set; }

    public BaseState StateIdle { get; private set; }
    public BaseState StateWalk { get; private set; }
    public BaseState StateAir { get; private set; }
    public BaseState StateJump { get; private set; }
    public BaseState StateWallRun { get; private set; }
    public BaseState StateDash { get; private set; }
    public BaseState StateDive { get; private set; }
    public BaseState StateDiveRoll { get; private set; }
    public BaseState StatePoleClimb { get; private set; }
    public BaseState StateLedgeGrab { get; private set; }

    public BaseState StateActionIdle { get; private set; }
    public BaseState StateAttack { get; private set; }

    public Vector3 WallNormal { get; set; }
    public Vector3? PendingDiveVelocity { get; set; }
    public float TimeSinceGrounded { get; set; }
    public bool CanUseCoyoteTime { get; set; }
    public float WallRunCooldown { get; set; }
    public float LedgeGrabCooldown { get; set; }
    public float PoleGrabCooldown { get; set; }
    public float DashCooldownTimer { get; set; }
    #endregion

    public override void _Ready()
    {
        Input.MouseMode = Input.MouseModeEnum.Captured;
        CacheCollisionNodes();
        InitializeAnimation();
        InitializeStates();
        if (CardScene == null)
        {
            GD.PushWarning("PlayerController: CardScene export is unassigned; card attacks will be skipped.");
        }
        if (BodyCollider == null)
        {
            GD.PushWarning("PlayerController: CollisionShape3D body collider not found; falling back to default radius.");
        }
    }

    private void CacheCollisionNodes()
    {
        BodyCollider = GetNodeOrNull<CollisionShape3D>("CollisionShape3D");
        PoleCheck = GetNodeOrNull<ShapeCast3D>("PoleCheck");
        RightWall = GetNodeOrNull<RayCast3D>("WallChecks/RightWall");
        LeftWall = GetNodeOrNull<RayCast3D>("WallChecks/LeftWall");
        LedgeWallRay = GetNodeOrNull<RayCast3D>("LedgeChecks/LedgeWallRay");
        LedgeTopRay = GetNodeOrNull<RayCast3D>("LedgeChecks/LedgeTopRay");
    }

    private void InitializeAnimation()
    {
        if (AnimationTree == null) return;

        AnimationNodeStateMachine stateMachine = AnimationTree.TreeRoot switch
        {
            AnimationNodeBlendTree blendTree => blendTree.GetNode("Locomotion") as AnimationNodeStateMachine,
            AnimationNodeStateMachine sm => sm,
            _ => null
        };

        // Ensure smooth crossfade transitions between all locomotion animation states.
        if (stateMachine != null)
        {
            foreach (StringName from in AnimStateNames)
            {
                if (!stateMachine.HasNode(from)) continue;
                foreach (StringName to in AnimStateNames)
                {
                    if (from == to || !stateMachine.HasNode(to) || stateMachine.HasTransition(from, to))
                        continue;

                    stateMachine.AddTransition(from, to, new AnimationNodeStateMachineTransition
                    {
                        XfadeTime = AnimCrossfadeSeconds
                    });
                }
            }
        }

        if (AnimationTree.TreeRoot is AnimationNodeBlendTree rootBlendTree
            && rootBlendTree.GetNode("AttackShot") is not AnimationNodeOneShot)
        {
            GD.PushError("PlayerController: Expected 'AttackShot' AnimationNodeOneShot in BlendTree.");
        }

        AnimationTree.Active = true;
        _animPlayback = AnimationTree.Get(AnimPlaybackPath).As<AnimationNodeStateMachinePlayback>();
        _animPlayback?.Start(AnimIdle);
    }

    private void InitializeStates()
    {
        StateIdle = LoadAndInitState($"{MoveFsmPath}/Idle");
        StateWalk = LoadAndInitState($"{MoveFsmPath}/Walk");
        StateAir = LoadAndInitState($"{MoveFsmPath}/Air");
        StateJump = LoadAndInitState($"{MoveFsmPath}/Jump");
        StateWallRun = LoadAndInitState($"{MoveFsmPath}/WallRun");
        StateDash = LoadAndInitState($"{MoveFsmPath}/Dash");
        StateDive = LoadAndInitState($"{MoveFsmPath}/Dive");
        StateDiveRoll = LoadAndInitState($"{MoveFsmPath}/DiveRoll");
        StatePoleClimb = LoadAndInitState($"{MoveFsmPath}/PoleClimb");
        StateLedgeGrab = LoadAndInitState($"{MoveFsmPath}/LedgeGrab");

        StateActionIdle = LoadAndInitState($"{ActionFsmPath}/ActionIdle");
        StateAttack = LoadAndInitState($"{ActionFsmPath}/Attack");

        ChangeMoveState(StateIdle);
        ChangeActionState(StateActionIdle);
    }

    private BaseState LoadAndInitState(string path)
    {
        var state = GetNodeOrNull<BaseState>(path);
        if (state == null)
        {
            GD.PushError($"PlayerController: Missing state node at '{path}'.");
            return null;
        }
        state.Init(this);
        return state;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event.IsActionPressed(InputActions.Jump))
        {
            _jumpBufferTimer = InputBufferDuration;
        }
        else if (@event.IsActionPressed(InputActions.Dash))
        {
            _dashBufferTimer = InputBufferDuration;
        }
        else if (@event is InputEventJoypadMotion && @event.IsAction(InputActions.Attack))
        {
            // An analog trigger reports "pressed" on every motion step past the deadzone; buffer only the first.
            bool held = @event.IsActionPressed(InputActions.Attack);
            if (held && !_attackTriggerHeld)
            {
                _attackBufferTimer = InputBufferDuration;
            }
            _attackTriggerHeld = held;
        }
        else if (@event.IsActionPressed(InputActions.Attack))
        {
            _attackBufferTimer = InputBufferDuration;
        }
        else if (@event.IsActionPressed(InputActions.Reset))
        {
            GetTree().ReloadCurrentScene();
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        UpdateTimers(dt);

        _currentMoveState?.PhysicsUpdate(delta);
        UpdateLocomotionBlend(dt);
        MoveAndSlide();

        _currentMoveState?.PostMoveUpdate(delta);

        if (GlobalPosition.Y < VoidRespawnY)
        {
            PlayerHaptics.PlayNow(PlayerHaptics.VoidFall);
            GetTree().ReloadCurrentScene();
            return;
        }

        // Sync camera follow to the post-move player transform so ActionFSM aims from current camera state.
        CameraRig?.SyncToTarget();
        _currentActionState?.PhysicsUpdate(delta);
    }

    private void UpdateTimers(float dt)
    {
        if (_jumpBufferTimer > 0f) _jumpBufferTimer -= dt;
        if (_dashBufferTimer > 0f) _dashBufferTimer -= dt;
        if (_attackBufferTimer > 0f) _attackBufferTimer -= dt;
        if (WallRunCooldown > 0f) WallRunCooldown -= dt;
        if (LedgeGrabCooldown > 0f) LedgeGrabCooldown -= dt;
        if (PoleGrabCooldown > 0f) PoleGrabCooldown -= dt;
        if (DashCooldownTimer > 0f) DashCooldownTimer -= dt;
    }

    public bool ConsumeJumpBuffer()
    {
        if (_jumpBufferTimer <= 0f) return false;
        _jumpBufferTimer = 0f;
        return true;
    }

    public bool ConsumeDashBuffer()
    {
        if (_dashBufferTimer <= 0f) return false;
        _dashBufferTimer = 0f;
        return true;
    }

    public bool ConsumeAttackBuffer()
    {
        if (_attackBufferTimer <= 0f) return false;
        _attackBufferTimer = 0f;
        return true;
    }

    public Vector2 GetMoveInput()
    {
        Vector2 raw = Input.GetVector(
            InputActions.MoveLeft,
            InputActions.MoveRight,
            InputActions.MoveForward,
            InputActions.MoveBack,
            0f
        );
        return InputActions.ShapeStick(raw, MoveStickInnerDeadzone, MoveStickOuterDeadzone);
    }

    public void ChangeMoveState(BaseState newState)
    {
        if (newState == null || newState == _currentMoveState) return;

        _currentMoveState?.Exit();
        _currentMoveState = newState;
        _currentMoveState.Enter();

        if (_currentMoveState != newState) return;

        string stateName = _currentMoveState.Name;
        TravelMoveAnimation(stateName);
        EmitSignal(SignalName.MoveStateChanged, stateName);
    }

    public void ChangeActionState(BaseState newState)
    {
        if (newState == null || newState == _currentActionState) return;

        _currentActionState?.Exit();
        _currentActionState = newState;
        _currentActionState.Enter();

        if (_currentActionState != newState) return;

        EmitSignal(SignalName.ActionStateChanged, _currentActionState.Name);
    }

    public void RestartActionState()
    {
        if (_currentActionState == null) return;

        BaseState state = _currentActionState;
        state.Exit();
        _currentActionState = null;
        state.Enter();

        if (_currentActionState == null)
        {
            _currentActionState = state;
        }
    }

    public void NotifyCardThrown()
    {
        if (AnimationTree != null)
        {
            if (AnimationTree.Get(AttackOneShotActivePath).AsBool())
            {
                AnimationTree.Set(AttackOneShotPath, (int)AnimationNodeOneShot.OneShotRequest.Abort);
                AnimationTree.Advance(0d);
            }
            AnimationTree.Set(AttackOneShotPath, (int)AnimationNodeOneShot.OneShotRequest.Fire);
        }
        EmitSignal(SignalName.CardThrown);
    }

    public void DebugLog(string message)
    {
        if (DebugLogging)
        {
            GD.Print(message);
        }
    }

    private void TravelMoveAnimation(string stateName)
    {
        if (_animPlayback == null) return;

        StringName target = stateName switch
        {
            "Idle" => AnimIdle,
            "Walk" => AnimWalk,
            "Jump" => AnimJump,
            "Air" => AnimAir,
            "WallRun" => AnimWallRun,
            "Dash" => AnimDash,
            "Dive" => AnimDive,
            "DiveRoll" => AnimDiveRoll,
            "PoleClimb" => AnimPoleClimb,
            "LedgeGrab" => AnimLedgeGrab,
            _ => AnimWalk
        };

        // Travel crossfades. A change that lands mid-fade would queue behind that fade, so snap instead.
        if (_animPlayback.GetFadingFromNode().IsEmpty)
            _animPlayback.Travel(target);
        else
            _animPlayback.Start(target);
    }

    private void UpdateLocomotionBlend(float dt)
    {
        if (AnimationTree == null) return;

        float velX = Velocity.X;
        float velZ = Velocity.Z;
        float speed = Mathf.Sqrt(velX * velX + velZ * velZ);
        float blendDelta = dt * LocomotionBlendSpeed;

        if (speed <= MinHorizontalSpeedThreshold)
        {
            _locomotionBlend = _locomotionBlend.MoveToward(Vector2.Zero, blendDelta);
            AnimationTree.Set(LocomotionBlendPath, _locomotionBlend);
            return;
        }

        // Basis is orthonormal; Transposed() avoids a full 3x3 matrix inversion.
        Vector3 localVelocity = GlobalTransform.Basis.Transposed() * new Vector3(velX, 0f, velZ);
        float localX = localVelocity.X;
        float localZ = localVelocity.Z;
        float directionMagnitude = Mathf.Sqrt(localX * localX + localZ * localZ);

        Vector2 targetBlend = Vector2.Zero;
        if (directionMagnitude > MinDirectionMagnitude)
        {
            float speedFactor = Mathf.Clamp(speed / Mathf.Max(RunSpeed, 0.01f), 0f, 1f);
            float invMagnitude = 1.0f / directionMagnitude;
            targetBlend = new Vector2(localX * invMagnitude * speedFactor, localZ * invMagnitude * speedFactor);
        }

        _locomotionBlend = _locomotionBlend.MoveToward(targetBlend, blendDelta);
        AnimationTree.Set(LocomotionBlendPath, _locomotionBlend);
    }
}
