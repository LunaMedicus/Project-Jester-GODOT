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
}
