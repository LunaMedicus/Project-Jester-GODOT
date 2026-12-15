using Godot;

/// <summary>
/// Cached StringName constants for input actions and AnimationTree parameters
/// to avoid per-frame string-to-StringName marshaling allocations.
/// </summary>
public static class InputActions
{
    public static readonly StringName MoveLeft = "move_left";
    public static readonly StringName MoveRight = "move_right";
    public static readonly StringName MoveForward = "move_forward";
    public static readonly StringName MoveBack = "move_back";
    public static readonly StringName Jump = "jump";
    public static readonly StringName Walk = "walk";
    public static readonly StringName Dash = "dash";
    public static readonly StringName Attack = "attack";
    public static readonly StringName Reset = "reset";

    public static readonly StringName CameraLeft = "camera_left";
    public static readonly StringName CameraRight = "camera_right";
    public static readonly StringName CameraUp = "camera_up";
    public static readonly StringName CameraDown = "camera_down";
    public static readonly StringName WheelUp = "wheel_up";
    public static readonly StringName WheelDown = "wheel_down";
    public static readonly StringName UiCancel = "ui_cancel";

    /// <summary>
    /// Radial stick shaping: nothing inside <paramref name="inner"/>, full deflection from <paramref name="outer"/>
    /// (worn sticks never reach 1.0), and a response curve in between. Keyboard input (length 1) passes through unchanged.
    /// Expects the raw vector from Input.GetVector(..., deadzone: 0).
    /// </summary>
    public static Vector2 ShapeStick(Vector2 raw, float inner, float outer, float exponent = 1f)
    {
        float length = raw.Length();
        if (length <= inner) return Vector2.Zero;

        float t = Mathf.Clamp((length - inner) / Mathf.Max(outer - inner, 0.001f), 0f, 1f);
        return raw / length * Mathf.Pow(t, exponent);
    }
}
