using Godot;

/// <summary>
/// Third-person camera controller with mouse/gamepad support.
/// Features physics-synced following, clamped pitch/zoom, and wall-run tilt.
///
/// Node Structure:
/// - CameraRig (this script, follows player)
///   - SpringArm3D (handles rotation, zoom, and collision avoidance; unrolled)
///     - Camera3D (the actual camera; applies roll tilt for wall-run feedback)
/// </summary>
public partial class CameraRig : Node3D
{
    #region References
    [Export] public Node3D PlayerTarget;
    [Export] public SpringArm3D SpringArm;
    [Export] public Camera3D GameplayCamera;
    #endregion

    #region Settings
    [Export] public float MouseSensitivity = 0.003f;
    [Export] public float ControllerYawSpeed = 240.0f;
    [Export] public float ControllerPitchSpeed = 145.0f;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float LookStickInnerDeadzone = 0.12f;
    [Export(PropertyHint.Range, "0.5,1,0.01")] public float LookStickOuterDeadzone = 0.95f;
    /// <summary>Above 1 gives fine aim near the centre and full turn speed at the rim.</summary>
    [Export(PropertyHint.Range, "1,4,0.1")] public float LookStickCurve = 2.2f;
    [Export] public bool InvertControllerY;
    [Export] public float TiltSpeed = 5.0f;

    /// <summary>Camera roll angle in degrees when wall running.</summary>
    [Export(PropertyHint.Range, "0,45,0.5")] public float WallRunTiltAngle = 15.0f;

    [Export(PropertyHint.Range, "-85,0,0.1")] public float MinVerticalAngle = -85f;
    [Export(PropertyHint.Range, "0,90,0.1")] public float MaxVerticalAngle = 45f;

    [ExportGroup("Zoom")]
    [Export] public float MinSpringLength = 1.5f;
    [Export] public float MaxSpringLength = 8.0f;
    [Export] public float ZoomStep = 0.5f;

    [Export] public Vector3 FollowOffset = new(0f, 1.5f, 0f);
    #endregion

    #region Tilt State
    public float CurrentTilt { get; private set; }
    public float TargetTilt { get; set; }
    #endregion

    /// <summary>
    /// Unrolled basis used by player movement so wall-run camera roll never skews input.
    /// </summary>
    public Basis MovementBasis => SpringArm != null ? SpringArm.GlobalTransform.Basis : GlobalTransform.Basis;

    public override void _Ready()
    {
        TopLevel = true;
        if (SpringArm != null)
        {
            SpringArm.SpringLength = Mathf.Clamp(SpringArm.SpringLength, MinSpringLength, MaxSpringLength);
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion mouseMotion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            RotateCamera(-mouseMotion.Relative.X * MouseSensitivity, -mouseMotion.Relative.Y * MouseSensitivity);
            return;
        }

        if (SpringArm != null)
        {
            if (@event.IsActionPressed(InputActions.WheelUp))
            {
                SpringArm.SpringLength = Mathf.Clamp(SpringArm.SpringLength - ZoomStep, MinSpringLength, MaxSpringLength);
                return;
            }
            if (@event.IsActionPressed(InputActions.WheelDown))
            {
                SpringArm.SpringLength = Mathf.Clamp(SpringArm.SpringLength + ZoomStep, MinSpringLength, MaxSpringLength);
                return;
            }
        }

        if (@event.IsActionPressed(InputActions.UiCancel))
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            return;
        }

        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }
            && Input.MouseMode == Input.MouseModeEnum.Visible)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        // PlayerController calls SyncToTarget() after MoveAndSlide() for zero-lag aiming.
        if (PlayerTarget is not PlayerController)
        {
            SyncToTarget();
        }
    }

    /// <summary>
    /// Synchronizes camera rig position to PlayerTarget immediately (also callable post-MoveAndSlide before aiming).
    /// </summary>
    public void SyncToTarget()
    {
        if (GodotObject.IsInstanceValid(PlayerTarget))
        {
            GlobalPosition = PlayerTarget.GlobalPosition + FollowOffset;
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        Vector2 camInput = InputActions.ShapeStick(
            Input.GetVector(
                InputActions.CameraLeft,
                InputActions.CameraRight,
                InputActions.CameraUp,
                InputActions.CameraDown,
                0f
            ),
            LookStickInnerDeadzone,
            LookStickOuterDeadzone,
            LookStickCurve
        );

        if (camInput != Vector2.Zero)
        {
            float pitchSign = InvertControllerY ? 1f : -1f;
            RotateCamera(
                -camInput.X * Mathf.DegToRad(ControllerYawSpeed) * dt,
                pitchSign * camInput.Y * Mathf.DegToRad(ControllerPitchSpeed) * dt
            );
        }

        if (GameplayCamera != null)
        {
            CurrentTilt = Mathf.Lerp(CurrentTilt, TargetTilt, Mathf.Min(1f, TiltSpeed * dt));
            Vector3 camRot = GameplayCamera.Rotation;
            camRot.Z = CurrentTilt;
            GameplayCamera.Rotation = camRot;
        }
    }

    private void RotateCamera(float moveX, float moveY)
    {
        if (SpringArm == null) return;

        Vector3 rot = SpringArm.Rotation;
        rot.X = Mathf.Clamp(rot.X + moveY, Mathf.DegToRad(MinVerticalAngle), Mathf.DegToRad(MaxVerticalAngle));
        rot.Y = Mathf.Wrap(rot.Y + moveX, -Mathf.Pi, Mathf.Pi);
        rot.Z = 0f;

        SpringArm.Rotation = rot;
    }
}
