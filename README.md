# Project Jester (Godot 4.8 C# / GDScript)

A 3D third-person movement-parkour and projectile-combat prototype built on **Godot 4.8 Mono (`net10.0`)** with **Jolt Physics** and the **Forward Plus** renderer.

---

## Table of Contents

1. [Tech Stack & Hybrid Architecture](#tech-stack--hybrid-architecture)
2. [Controls & Input Buffering](#controls--input-buffering)
3. [Player Controller & Dual FSM Lifecycle](#player-controller--dual-fsm-lifecycle)
4. [Movement & Parkour Mechanics](#movement--parkour-mechanics)
5. [Camera System](#camera-system)
6. [Test Course](#test-course)
7. [Gamepad Vibration](#gamepad-vibration)
8. [Combat, Projectiles, & Enemies](#combat-projectiles--enemies)
9. [Animation Architecture](#animation-architecture)
10. [Physics Layers, Masks, & Sensors](#physics-layers-masks--sensors)
11. [Scene & Repository Structure](#scene--repository-structure)
12. [Building & Running the Test Suite](#building--running-the-test-suite)

---

## Tech Stack & Hybrid Architecture

| Component | Configuration | Source |
| :--- | :--- | :--- |
| **Engine / SDK** | Godot 4.8 Mono (`Godot.NET.Sdk/4.8.0`, `net10.0`) | `Jest_Proj.csproj`, `project.godot` |
| **Physics Engine** | Jolt Physics (`3d/physics_engine="Jolt Physics"`) | `project.godot` |
| **Renderer** | Forward Plus | `project.godot` |
| **Main Scene** | `Main.tscn` (`uid://cxabkxvncgeip`) | `project.godot` |

Project Jester separates systems by runtime responsibility:

- **C# (Hot Physics Loops, Dual FSM, Math, & Typed Contracts)**:
  - `Scripts/States/PlayerController.cs` — orchestrates `MoveFSM`, `ActionFSM`, input buffering, centralized cooldowns, `AnimationTree` crossfades, and post-move camera syncing.
  - `Scripts/States/BaseState.cs` & `Scripts/States/GroundedState.cs` — `-Z` forward helpers, camera-relative basis math, air steering, and parkour sensor checks.
  - `Scripts/States/*` — focused single-responsibility state scripts (`IdleState`, `WalkState`, `JumpState`, `AirState`, `DashState`, `DiveState`, `DiveRollState`, `WallRunState`, `PoleClimbState`, `LedgeGrabState`, `ActionIdleState`, `AttackState`).
  - `Scripts/CameraRig.cs` — spring-arm orbit/zoom, wall-run roll tilt, unrolled `MovementBasis`, and `SyncToTarget()`.
  - `Scripts/CardProjectile.cs`, `Scripts/Enemies/FloatingMask.cs`, `Scripts/Interfaces/IDamageable.cs` — anti-tunneling projectile sweep, enemy chase AI, and typed damage contract.
  - `Scripts/InputActions.cs` — cached `StringName` constants avoiding per-frame string-to-`StringName` marshaling.
- **GDScript (Event-Driven HUD, Visual Tweens, Scene Glue, & Integration Tests)**:
  - `Scripts/UI/GameplayHud.gd` — signal-driven crosshair and state readout (zero C# polling per frame).
  - `Scripts/Enemies/FloatingMaskVisuals.gd` — hover sine bob and `Tween` hit-flash + squash/stretch driven by `FloatingMask.Damaged`.
  - `Scripts/Level/ProjectileContainer.gd` — scene-scoped `"ProjectileContainer"` node so scene reloads clear active projectiles automatically.
  - `Tests/MechanicsTest.gd` — deterministic headless integration test suite run via `Tests/run_tests.sh`.

---

## Controls & Input Buffering

Bindings are configured in `project.godot` and referenced in C# via `InputActions`:

| Action (`InputActions`) | Keyboard / Mouse | Gamepad | Notes |
| :--- | :--- | :--- | :--- |
| `MoveForward` / `MoveBack` / `MoveLeft` / `MoveRight` | `W` `S` `A` `D` or Arrow Keys | Left Stick (`axis 0 / 1`) | Camera-relative XZ input; analog magnitude scales walk/run speed |
| `Walk` | `Shift` | — | Hold for slow walk (`4.0`) vs default run (`10.0`) |
| `Jump` | `Space` | `LB` or `A` (buttons `9`, `0`) | Buffered (`0.12s`); release early for variable jump height |
| `Dash` | `Q` | `RB` or `B` (buttons `10`, `1`) | Buffered (`0.12s`); Dash on ground, Slide-hop during Dash, Dive in air |
| `Attack` | `E` or `Right Mouse` | `RT` or `X` (axis `5`, button `2`) | Buffered (`0.12s`); throws `CardProjectile` from `ActionFSM` |
| `Reset` | `R` | `View` / `Back` (button `4`) | Calls `GetTree().ReloadCurrentScene()` |
| `CameraLeft` / `Right` / `Up` / `Down` | Mouse Motion (when captured) | Right Stick (`axis 2 / 3`) | Left-click recaptures mouse; `ui_cancel` (`Esc`, pad `Start`) releases mouse |
| `WheelUp` / `WheelDown` | Mouse Wheel Up / Down | D-pad Up / Down | Adjusts `SpringArm3D.SpringLength` between `1.5m` and `8.0m` |

The core verbs sit on the shoulders so the right thumb never leaves the camera stick; the face buttons are duplicates. `ui_cancel` is overridden in `project.godot` because Godot's built-in one includes pad `B`, which is also `Dash`. Both sticks are read raw and shaped by `InputActions.ShapeStick` (radial inner and outer deadzone; the camera stick adds a response curve); keyboard input passes through unchanged.

All action presses for `Jump`, `Dash`, and `Attack` are captured in `PlayerController._UnhandledInput` into `0.12s` (`InputBufferDuration`) timers and consumed via `ConsumeJumpBuffer()`, `ConsumeDashBuffer()`, and `ConsumeAttackBuffer()`.

---

## Player Controller & Dual FSM Lifecycle

`PlayerController` runs **two independent state machines** in parallel so upper-body attacks layer cleanly over any locomotion state without interrupting movement or parkour:

```mermaid
flowchart TD
	Frame["Physics Frame (PlayerController._PhysicsProcess)"] --> Timers["1. UpdateTimers(dt)\n(input buffers + move cooldowns)"]
	Timers --> MovePre["2. MoveFSM.PhysicsUpdate(delta)\n(read input, transitions, set Velocity)"]
	MovePre --> Blend["3. UpdateLocomotionBlend(dt)\n(local-space WalkState BlendSpace2D)"]
	Blend --> MoveSlide["4. MoveAndSlide()\n(Jolt physics resolution)"]
	MoveSlide --> MovePost["5. MoveFSM.PostMoveUpdate(delta)\n(same-tick IsOnFloor() & slide-collision checks)"]
	MovePost --> CamSync["6. CameraRig.SyncToTarget()\n(snap camera pivot to post-move position)"]
	CamSync --> Action["7. ActionFSM.PhysicsUpdate(delta)\n(aim & throw from current camera transform)"]
```

### Why `PostMoveUpdate` + `SyncToTarget` Order Matters
1. **Zero 1-frame collision lag**: Floor checks (`IsOnFloor()`), dive bonks (`GetSlideCollision`), and ceiling hits happen in `PostMoveUpdate` *after* `MoveAndSlide()` updates `CharacterBody3D` contact state, eliminating stale collision reads from the previous tick.
2. **Zero-lag third-person aiming**: `CameraRig` skips its own `_PhysicsProcess` follow when `PlayerTarget is PlayerController`; instead `PlayerController` calls `CameraRig.SyncToTarget()` *after* `MoveAndSlide()` and immediately *before* `ActionFSM.PhysicsUpdate()`, so aim raycasts match the exact rendered camera transform.
3. **Side-effect-free state transitions**: `ChangeMoveState` / `ChangeActionState` call `Exit()` -> update current reference -> `Enter()`, and verify `_currentMoveState == newState` before playing animations or emitting signals—allowing parkour states (`WallRunState`, `PoleClimbState`, `LedgeGrabState`) to validate sensors inside `Enter()` and bail cleanly to `StateAir` without corrupting timers, cooldowns, or signals.

### MoveFSM State Graph

```mermaid
stateDiagram-v2
	[*] --> Idle
	Idle --> Walk : "Move input != 0"
	Walk --> Idle : "Move input == 0"
	Idle --> Jump : "ConsumeJumpBuffer()"
	Walk --> Jump : "ConsumeJumpBuffer()"
	Idle --> Dash : "DashCooldown <= 0 & ConsumeDashBuffer()"
	Walk --> Dash : "DashCooldown <= 0 & ConsumeDashBuffer()"
	Idle --> Air : "PostMoveUpdate: !IsOnFloor()"
	Walk --> Air : "PostMoveUpdate: !IsOnFloor()"

	Dash --> DiveRoll : "IsOnFloor() & ConsumeDashBuffer()"
	Dash --> Walk : "Timer <= 0 & IsOnFloor()"
	Dash --> Idle : "Timer <= 0 & IsOnFloor()"
	Dash --> Air : "Timer <= 0 & !IsOnFloor()"

	DiveRoll --> Jump : "IsOnFloor() & ConsumeJumpBuffer()"
	DiveRoll --> Air : "PostMoveUpdate: !IsOnFloor()"
	DiveRoll --> Walk : "Timer <= 0 & IsOnFloor()"
	DiveRoll --> Idle : "Timer <= 0 & IsOnFloor()"

	Jump --> Air : "Velocity.Y < 0"
	Jump --> Dive : "ConsumeDashBuffer()"
	Jump --> PoleClimb : "PoleCheck + MoveForward"
	Jump --> WallRun : "PostMoveUpdate: Right/LeftWall"
	Jump --> Walk : "PostMoveUpdate: landed"
	Jump --> Idle : "PostMoveUpdate: landed"

	Air --> Jump : "CoyoteTime <= 0.15s & JumpBuffer"
	Air --> Dive : "ConsumeDashBuffer()"
	Air --> PoleClimb : "PoleCheck + MoveForward"
	Air --> LedgeGrab : "Velocity.Y < 0 & LedgeSensors"
	Air --> WallRun : "RightWall / LeftWall ray hit"
	Air --> Walk : "PostMoveUpdate: IsOnFloor()"
	Air --> Idle : "PostMoveUpdate: IsOnFloor()"

	Dive --> LedgeGrab : "TryGrabLedge()"
	Dive --> WallRun : "TryStartWallRun()"
	Dive --> Air : "PostMoveUpdate: wall bonk"
	Dive --> DiveRoll : "IsOnFloor() & Dash held/buffered"
	Dive --> Walk : "IsOnFloor() (short dive or no roll)"
	Dive --> Idle : "IsOnFloor() (short dive or no roll)"

	WallRun --> Air : "Wall lost / Ceiling / WallJump"
	WallRun --> Dive : "ConsumeDashBuffer() (WallDive)"
	WallRun --> Walk : "PostMoveUpdate: IsOnFloor()"
	WallRun --> Idle : "PostMoveUpdate: IsOnFloor()"

	PoleClimb --> Air : "Jump off / Top-out / Drop"
	PoleClimb --> Walk : "PostMoveUpdate: IsOnFloor() & MoveBack"
	PoleClimb --> Idle : "PostMoveUpdate: IsOnFloor() & MoveBack"

	LedgeGrab --> Air : "Climb up (W) / Drop (S) / Jump back (Space)"
```

### ActionFSM State Graph

```mermaid
stateDiagram-v2
	[*] --> ActionIdle
	ActionIdle --> Attack : "ConsumeAttackBuffer() & CardScene != null"
	Attack --> Attack : "Timer <= 0 & _queuedFollowup (RestartActionState)"
	Attack --> ActionIdle : "Timer <= 0 & no followup (or CardScene missing)"
```

---

## Movement & Parkour Mechanics

All horizontal character facing follows **Godot's `-Z` forward convention** (`Atan2(-dir.X, -dir.Z)`), smoothed via `LerpAngle` in `BaseState.RotateCharacter`.

### Grounded, Jump, & Air Control
- **Walk / Run (`IdleState`, `WalkState`, `GroundedState`)**: Reads camera-relative XZ input (`GetCameraRelativeDirection`) using unrolled `CameraRig.MovementBasis.X` so steep camera pitches never invert forward direction. Speed interpolates smoothly with stick strength between `0` and `WalkSpeed` (`4.0`) or `RunSpeed` (`10.0`).
- **Jump & Coyote Time (`JumpState`, `AirState`)**: Launches at `JumpVelocity` (`10.0`). Releasing `Jump` while rising cuts upward velocity in half (`JumpCutMultiplier = 0.5f`). Leaving a ledge sets `CanUseCoyoteTime = true` for `0.15s`.
- **Momentum-Preserving Air Control (`BaseState.ApplyAirMovement`)**: If horizontal speed is at or below `RunSpeed * AirSpeedMultiplier` (`5.0`), air input accelerates toward `5.0`; if higher (e.g., from a dash, dive, or wall jump), `ApplyAirMovement` preserves the current horizontal speed magnitude while steering direction up to `AirAcceleration` (`25.0`).

### Dash, Dive, & Dive Roll
- **Ground Dash (`DashState`)**: Launches at `DashSpeed` (`20.0`) for `0.2s` (`DashCooldown = 0.35s` on exit). Pressing `Dash` again while grounded slide-hops directly into `DiveRoll`.
- **Aerial Dive (`DiveState`)**: Drives forward at `DiveForwardSpeed` (`20.0`) with `-10.0` Y velocity (or accepts `PendingDiveVelocity` when triggered from `WallRun`).
  - **Wall Bonk (`TryBonk`)**: Checks `GetSlideCollision` normals post-move; non-floor obstacle impacts (`|normal.Y| < 0.5`) damp horizontal velocity to `20%`, zero vertical speed, and exit to `Air`.
  - **Roll on Land (`TryLand`)**: Once `_diveElapsedTime >= MinDiveTimeForRoll` (`0.05s`), holding or buffering `Dash` transitions into `DiveRoll`.
- **Dive Roll (`DiveRollState`)**: Preserves `clamp(max(15.0, landingSpeed * 0.6), 0, MaxSpeed 35.0)` with steering (`RollControlStrength = 10.0`), friction (`RollFriction = 2.0`), and instant `Jump` slide-hop cancellation.

### Wall Run (`WallRunState`)
- **Entry & Validation**: Triggered in air/jump/dive when `WallRunCooldown <= 0` and either `WallChecks/RightWall` or `LeftWall` hits a near-vertical wall (`|normal.Y| < 0.3`). `Enter()` validates `wallTangent = WallNormal.Cross(Vector3.Up)` *before* touching cooldowns or `Velocity.Y` (preserving rising momentum or arresting downward falls cleanly at `0`).
- **Corner Continuity & Wall Side Locking**: When both rays detect surfaces at an inner/outer corner, `_runningOnRightWall` preserves side continuity and `_lastRunDirection` preserves forward alignment (`Dot >= 0`).
- **Exits**: Holding `W` runs at `WallRunSpeed` (`20.0`) under reduced `WallRunGravity` (`6.0`) and tilts the camera (`15°`). Exiting hits `WallExitCooldown` (`0.25s`, gated by `_enteredSuccessfully`):
  - **WallJump (`Space`)**: Combines preserved tangential wall-run speed + `WallNormal * WallJumpForce (8.0)` + `Up * JumpVelocity (10.0)` + camera-relative input steer (`0.5` influence).
  - **WallDive (`Dash`)**: Projects camera forward onto the wall plane when looking into the wall and launches outward (`WallNormal * 0.75 + camForward`) via `PendingDiveVelocity` with `WallDiveCooldown = 0.30s`.
  - **Ceiling Exit**: Exits to `Air` in `PostMoveUpdate` if a slide collision hits a ceiling (`normal.Y < -0.5`).

### Pole Climb (`PoleClimbState`)
- **Detection & Entry**: Triggered via `PoleCheck` (`ShapeCast3D` sphere `r=0.5`, cast `-0.5` forward on layer 4 `"Climbable"`) while pressing `MoveForward`. `ResolveShapeCenterNode` extracts the world transform of the specific colliding `CollisionShape3D` rather than only the parent body.
- **Supported Climbable Geometry**:
  - Computes Minkowski `+Y` top-out height (`TryComputeShapeTopY`) and conservative horizontal bounds (`TryGetShapeHorizontalRadius`) for **`CylinderShape3D`**, **`CapsuleShape3D`**, **`BoxShape3D`**, and **`SphereShape3D`** poles, accounting for world rotation and scale.
  - For upright/yaw-rotated `BoxShape3D` poles, `ComputeRoundedBoxRayRadiusXZ` computes the exact **2D Minkowski rounded-box (`box ⊕ circle(margin)`)** ray intersection across flat X/Z faces and circular corner arcs so orbiting around rectangular/non-square boxes maintains exact perpendicular capsule clearance (`playerRadius + 0.05m` gap) at every oblique angle.
- **Camera-Relative Orbiting**: Latches `_orbitSign` once when orbit input begins (preserving sign through radial alignment deadzones) so continuous 360° circling stays consistent relative to camera perspective.
- **Combined Velocity Pass & Exits**: Routes tangential + radial correction and vertical climbing (`_verticalInput * RunSpeed`) through the single `MoveAndSlide()` tick, snaps facing to `_poleCenterXZ` in `PostMoveUpdate`, requires `_verticalInput > 0` *and* `GlobalPosition.Y >= _poleTopY` to pop up on top-out, and applies `PoleExitCooldown = 0.25s` after valid exits.

### Ledge Grab (`LedgeGrabState`)
- **Sensors**: Uses dual `RayCast3D` probes under `LedgeChecks/` (`LedgeWallRay` at `y=0.1, z=-0.2` hitting a near-vertical wall `|normal.Y| < 0.3`, paired with `LedgeTopRay` at `y=0.6, z=-0.2` remaining clear).
- **Behavior**: Validates `TryCheckLedge` side-effect-free on `Enter()`, zeros velocity, snaps rotation into `-WallNormal`, and lets the player **Climb Up** (`W`, launches forward/up), **Drop Down** (`S`), or **Jump Back** (`Space` along `+Z + Up`) with `LedgeExitCooldown = 0.25s`.

---

## Camera System

Managed by `Scripts/CameraRig.cs` attached to `Player/CamOrigin` (`TopLevel = true`):

- **Unrolled `MovementBasis`**: Rotation around `Y` (yaw, wrapped `[-π, π]`) and `X` (pitch, clamped `[-85°, 45°]`) lives on `SpringArm3D` (`Z = 0`), while wall-run camera roll (`CurrentTilt -> TargetTilt`) is applied only on the child `Camera3D`. Player movement reads `CameraRig.MovementBasis` so camera roll never skews movement vectors.
- **Orbit & Zoom**: Supports mouse motion when captured, right-stick camera rotation (`ControllerYawSpeed = 240°/s`, `ControllerPitchSpeed = 145°/s`, `LookStickCurve = 2.2`, optional `InvertControllerY`), and scroll-wheel zoom (`SpringLength` clamped `1.5m–8.0m`, `margin = 0.5m` camera collision avoidance).
- **Synced Following**: Followed via `PlayerController` calling `SyncToTarget()` directly after `MoveAndSlide()`.

---

## Test Course

`Main.tscn` is both the playable test course and the fixture `Tests/MechanicsTest.gd` loads, so existing nodes keep their names and transforms and new geometry stays out of the positions the tests teleport to. Surfaces are colour-coded: grey floors, blue wall-run walls, orange climbables, a gold lip where a ledge can be grabbed.

| Station | Node(s) | What it is sized for |
| :--- | :--- | :--- |
| Pole climb | `Pole`, `PoleDeck` | The deck sits beside the pole top (the top-out pops `2.8m` above it) and doubles as a `10m` perch to dive from onto `Floor3` |
| Ledge grab | `LedgeBlock` on `Floor3` | Top is `5.8m` above the slab: above the `5.08m` jump apex, inside the `5.25–6.5m` grab window. `9m` deep because the climb-up lands about `6.8m` in |
| Wall-run | `WallRunWall`, `FinishPlatform` past `Floor5` | The platform top is `6m` above the slab and `18m` out, beyond a plain running jump; the wall-run carries you onto it |
| Card range | `TargetMask` on `FinishPlatform` | Outside `AggroRange` from `Floor5`, so it stays put as a long-range target until you cross |

The gaps between the three original slabs (`7.6m`, `11.6m`) are shorter than a running jump (`20m`), so `Floor2` and `Floor4` remain optional wall-run practice.

---

## Gamepad Vibration

`Scripts/PlayerHaptics.cs` (node `Player/Haptics`) owns all vibration:

- **One-shot pulses** for jump, dash, dive, dive bonk, dive roll, wall-run latch, wall-jump, ledge and pole grab, card throw, card hit, enemy kill, landings (scaled by impact speed, silent below `2.5 m/s`, heavy above `11.5 m/s`) and the void fall. Most are driven by the existing `MoveStateChanged` and `CardThrown` signals; the rest call `PlayerHaptics.Play(...)`.
- **A continuous level** for wall-running and pole climbing, recomputed from the live state and speed every physics tick.
- **Mixing** takes the per-motor maximum, never a sum (Godot silently drops magnitudes above `1.0`).
- **Leases**: every send lasts `0.15s` and is renewed while needed, so a scene reload, pause, or crash cannot leave the pad vibrating.
- **Device**: only the pad that last produced input is driven; a key or mouse press hands control back, so keyboard players never feel an idle pad.
- **`Intensity`** (`0..1` export, `0` = off) scales everything.

---

## Combat, Projectiles, & Enemies

- **Hand Selection & Wall-Clear Spawning (`AttackState.cs`)**:
  - `SelectHandSpawnPoint` checks `Player.RightWall`: if flush against a right-side wall, swaps to `LeftHandPos` (`-0.45, 0.25, -0.6`); otherwise uses `RightHandPos` (`0.45, 0.25, -0.6`).
  - `ResolveSafeSpawnPosition` casts from player chest height (`+0.45`) to the hand marker and pulls back by `0.08m` (`SpawnWallClearance`) if blocked by geometry so cards never spawn inside walls.
- **Pivot-Plane Aim Raycast (`CalculateAimDirection`)**:
  - Starts the screen-center aim ray at the camera pivot plane (`max(0.25, (pivotOrigin - rayOrigin).Dot(rayDir))`), ensuring enemies positioned *behind* the player relative to the third-person camera never intercept the aim ray.
  - Filters `PhysicsRayQueryParameters3D` to `World + Enemies` (`(1u << 0) | (1u << 2)`), excluding the player RID.
- **Follow-Up Combo Chaining**: Buffering an attack during `AttackDuration` (`0.2s`) sets `_queuedFollowup` and calls `Player.RestartActionState()` cleanly (`Exit() -> Enter()`).
- **Anti-Tunneling Projectile (`CardProjectile.cs`)**:
  - Spawned deferred into the `"ProjectileContainer"` node (`Main.tscn/Projectiles`, managed by `ProjectileContainer.gd`), `TopLevel = true`, flying at `LaunchSpeed = 40.0` with visual spin (`Damage = 10.0`, `Lifetime = 5.0s`).
  - Combines an `Area3D` `Hitbox` (`BodyEntered`) with a per-physics-frame `IntersectRay` sweep from `_prevPosition` to `GlobalPosition` against `World + Enemies` so fast throws cannot tunnel through thin walls or enemies. Deals damage via `IDamageable.TakeDamage(Damage)`.
- **Enemy (`FloatingMask.cs` + `FloatingMaskVisuals.gd`)**:
  - `FloatingMask` (`CharacterBody3D`, `MaxHealth = 30.0`, `ChaseSpeed = 3.0`, `StopDistance = 2.0`) finds the `"Player"` group, chases and smoothly faces them (with vertical collinearity fallback), emits `Damaged(amount, currentHealth, maxHealth)` and `Died()`, and frees itself on death.
  - `FloatingMaskVisuals.gd` duplicates the surface material per instance, drives continuous sine hover bobbing, and listens to `Damaged` to play an elastic squash/stretch and red albedo hit-flash `Tween`.

---

## Animation Architecture

Configured in `player.tscn` (`AnimationTree` + `AnimationPlayer` with libraries `ANIM` from `ANIM.res` and `UAL1_Standard` from `UAL1_Standard.glb`):

```
AnimationNodeBlendTree (tree_root)
├── Locomotion (AnimationNodeStateMachine, 0.1s auto-crossfades injected in InitializeAnimation)
│   ├── Idle        (UAL1_Standard/Idle)
│   ├── WalkState   (AnimationNodeBlendSpace2D — local X/Z velocity normalized by RunSpeed)
│   ├── Jump        (UAL1_Standard/Jump_Start)
│   ├── Air         (UAL1_Standard/Jump)
│   ├── WallRun     (UAL1_Standard/Sprint)
│   ├── Dash        (UAL1_Standard/Sprint)
│   ├── Dive        (ANIM/NinjaJump_Idle)
│   ├── DiveRoll    (UAL1_Standard/Roll)
│   ├── PoleClimb   (ANIM/Idle_Rail)
│   └── LedgeGrab   (ANIM/Idle_Rail)
└── AttackShot (AnimationNodeOneShot, filter_enabled = true on upper-body/spine/head/arm/hand bones)
    └── input 1: ANIM/OverhandThrow (fadein 0.05s, fadeout 0.15s)
```

- When `PlayerController.NotifyCardThrown()` fires, if `parameters/AttackShot/active` is already `true`, it sends `OneShotRequest.Abort` + `Advance(0)` before firing `OneShotRequest.Fire` so rapid follow-up throws restart the throw animation cleanly.
- `UpdateLocomotionBlend()` transforms world horizontal velocity into character-local space via `GlobalTransform.Basis.Transposed()` to avoid full 3×3 matrix inversion.

---

## Physics Layers, Masks, & Sensors

Defined in `project.godot`:

| Layer | Bit Value | Name | Assigned To |
| :--- | :---: | :--- | :--- |
| **Layer 1** | `1` | `World` | `Main.tscn` floors (`Floor`, `Floor2`–`Floor5`), obstacle `StaticBody3D`, `LedgeBlock`, `PoleDeck`, `WallRunWall`, `FinishPlatform` |
| **Layer 2** | `2` | `Player` | `Player` (`collision_layer = 2`, `collision_mask = 5` → World + Enemies) |
| **Layer 3** | `4` | `Enemies` | `FloatingMask` (`collision_layer = 4`, `collision_mask = 3` → World + Player) |
| **Layer 4** | `8` | `Climbable` | `Main.tscn/Pole` (`collision_layer = 8`) |

- `Card.tscn/Hitbox` (`Area3D`): `collision_layer = 0`, `collision_mask = 5` (World + Enemies); `CardProjectile` ray sweep uses `(1u << 0) | (1u << 2)` (`5`).
- **Player Sensors** (`player.tscn`):
  - `WallChecks/RightWall`: `RayCast3D`, `target_position = (0.8, 0, 0)`, mask `1` (`World`).
  - `WallChecks/LeftWall`: `RayCast3D`, `target_position = (-0.8, 0, 0)`, mask `1` (`World`).
  - `PoleCheck`: `ShapeCast3D` (`SphereShape3D r=0.5`), `target_position = (0, 0, -0.5)`, mask `8` (`Climbable`).
  - `LedgeChecks/LedgeWallRay`: `RayCast3D`, origin `(0, 0.1, -0.2)`, `target_position = (0, 0, -1)`, mask `1` (`World`).
  - `LedgeChecks/LedgeTopRay`: `RayCast3D`, origin `(0, 0.6, -0.2)`, `target_position = (0, 0, -1)`, mask `1` (`World`).

---

## Scene & Repository Structure

```
Project-Jester-GODOT/
├── project.godot                        # Engine settings, input map, Jolt physics, physics layer names
├── Jest_Proj.csproj / Jest_Proj.sln     # Godot.NET.Sdk 4.8.0 (net10.0) C# project
├── Main.tscn                            # Test course: Floors, Pole, stations (see Test Course), Player, FloatingMasks, Projectiles, GameplayHud
├── player.tscn                          # Player CharacterBody3D, AnimationTree, CameraRig, MoveFSM, ActionFSM, sensors, Mannequin_F2 rig
├── Card.tscn                            # Thrown CardProjectile RigidBody3D + Hitbox Area3D
├── FloatingMask.tscn                    # FloatingMask CharacterBody3D + MeshInstance3D visuals + SphereShape3D collider
├── ANIM.res / mannequin_f_2.res         # Animation library & character mesh resources
├── UAL1_Standard.glb / Mannequin_F.glb  # Standard locomotion animation library & mannequin model
├── Scripts/
│   ├── CameraRig.cs
│   ├── CardProjectile.cs
│   ├── InputActions.cs
│   ├── Interfaces/IDamageable.cs
│   ├── Enemies/
│   │   ├── FloatingMask.cs
│   │   └── FloatingMaskVisuals.gd
│   ├── Level/
│   │   └── ProjectileContainer.gd
│   ├── UI/
│   │   └── GameplayHud.gd
│   └── States/
│       ├── PlayerController.cs
│       ├── BaseState.cs
│       ├── GroundedState.cs
│       ├── IdleState.cs
│       ├── WalkState.cs
│       ├── JumpState.cs
│       ├── AirState.cs
│       ├── DashState.cs
│       ├── DiveState.cs
│       ├── DiveRollState.cs
│       ├── WallRunState.cs
│       ├── PoleClimbState.cs
│       ├── LedgeGrabState.cs
│       ├── ActionIdleState.cs
│       └── AttackState.cs
└── Tests/
    ├── run_tests.sh                     # Warning-free build, headless boot smoke check, and mechanics test runner
    └── MechanicsTest.gd                 # Deterministic integration test suite (idle, jump, coyote, dash/dive/roll, wall run, ledge, pole, attack)
```

---

## Building & Running the Test Suite

Run the full automated verification pipeline (requires `.NET 10` SDK and Godot 4.8 Mono; override binary path via `GODOT_BIN=/path/to/Godot` if not on `PATH` or at `/Applications/Godot_mono.app/Contents/MacOS/Godot`):

```bash
./Tests/run_tests.sh
```

`Tests/run_tests.sh` executes three checked gates in order:
1. **`dotnet build Jest_Proj.csproj -warnaserror`** — enforces zero compiler warnings or errors.
2. **Headless boot smoke check** (`Godot --headless --path . --quit`) — verifies clean scene/script startup without `ERROR:` or `Unhandled exception` log entries.
3. **Mechanics integration suite** (`Godot --headless --path . --script res://Tests/MechanicsTest.gd`) — runs deterministic physics-frame simulations across all movement states, parkour shapes (`CylinderShape3D`, tilted `CapsuleShape3D`, square & non-square rectangular `BoxShape3D` Minkowski rounded-box orbits), wall/ledge/camera math, and projectile combat (`ALL_MECHANICS_TESTS_PASSED`).
