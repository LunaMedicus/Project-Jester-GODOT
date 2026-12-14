# Architecture & Code Organization

## Overview
Project Jester uses a Dual Finite State Machine player controller paired with a hybrid C# + GDScript architecture optimized for Godot 4.8 (Jolt Physics).

## Language Split
- **C# (Hot Physics, State Machines, & Typed Contracts)**:
  - `Scripts/States/PlayerController.cs`: Dual FSM orchestration (`MoveFSM` + `ActionFSM`), `_UnhandledInput` input buffering, centralized cooldown timers, `AnimationTree` crossfade & upper-body `OneShot` orchestration, and pre/post-`MoveAndSlide()` lifecycle (`PhysicsUpdate` -> `MoveAndSlide` -> `PostMoveUpdate`).
  - `Scripts/States/BaseState.cs` & `Scripts/States/GroundedState.cs`: Shared `-Z` forward helpers (`GetCameraForwardXZ`, `GetCameraRelativeDirection`, `RotateCharacter`), acceleration-based air steering, and parkour sensor checks.
  - `Scripts/States/*`: Focused single-responsibility movement (`IdleState`, `WalkState`, `JumpState`, `AirState`, `DashState`, `WallRunState`, `DiveState`, `DiveRollState`, `PoleClimbState`, `LedgeGrabState`) and action (`ActionIdleState`, `AttackState`) states.
  - `Scripts/CameraRig.cs`: Unrolled `MovementBasis`, post-delta pitch/zoom clamping, wall-run camera roll tilt, and `SyncToTarget()` before aiming.
  - `Scripts/CardProjectile.cs`, `Scripts/Enemies/FloatingMask.cs`, `Scripts/Interfaces/IDamageable.cs`: Decoupled projectile ray-sweep anti-tunneling and enemy behavior.
  - `Scripts/InputActions.cs`: Cached `StringName` constants preventing per-frame string marshaling.

- **GDScript (Event-Driven UI, Tween VFX, Scene Glue, & Tests)**:
  - `Scripts/UI/GameplayHud.gd`: Signal-driven HUD and center crosshair with throw-pulse `Tween`.
  - `Scripts/Enemies/FloatingMaskVisuals.gd`: Hover bobbing and hit-flash `Tween` driven by `FloatingMask.Damaged`.
  - `Scripts/Level/ProjectileContainer.gd`: Scene-scoped container ensuring scene reloads clean up active projectiles.
  - `Tests/MechanicsTest.gd`: Deterministic Godot headless integration test suite (`Godot --headless --path . --script res://Tests/MechanicsTest.gd`).
