extends SceneTree
## Deterministic headless test suite for Project Jester mechanics, state transitions,
## camera clamping, input buffering, cooldowns, projectiles, and enemy interactions.
## Run: Godot --headless --path . --script res://Tests/MechanicsTest.gd

var _failures: Array[String] = []


func _assert(cond: bool, msg: String) -> void:
	if not cond:
		_failures.append(msg)
		push_error("ASSERT FAILED: " + msg)


func _init() -> void:
	var main_scene := load("res://Main.tscn") as PackedScene
	_assert(main_scene != null, "Failed to load res://Main.tscn")
	if main_scene == null:
		quit(1)
		return

	var world := main_scene.instantiate()
	root.add_child(world)
	call_deferred("_run_all", world)


func _run_all(world: Node) -> void:
	await create_timer(0.05).timeout

	var player := world.get_node("Player") as CharacterBody3D
	var cam_rig := player.get_node("CamOrigin") as Node3D
	var anim_tree := player.get_node("AnimationTree") as AnimationTree
	var playback := anim_tree.get("parameters/Locomotion/playback") as AnimationNodeStateMachinePlayback
	var mask := world.get_node("FloatingMask") as CharacterBody3D
	var projectiles := world.get_node("Projectiles")

	_test_input_separation()
	_test_gamepad_bindings(player)
	_test_sensor_masks(player)
	_test_coyote_and_buffers(player)
	await _test_animation_crossfade_and_oneshot(player, anim_tree, playback)
	await _test_cooldowns(world, player)
	await _test_pole_orbit(world, player)
	await _test_pole_offset_and_exits(world, player)
	await _test_pole_shapes(world, player)
	await _test_wall_run_integrated_and_ceiling_exit(world, player, cam_rig)
	await _test_dive_bonk_and_roll_buffers(world, player)
	await _test_ledge_grab_and_slide_hop(world, player)
	_test_camera_clamps(cam_rig)
	await _test_attack_clearance_hand_switch_and_in_flight_hit(world, player, cam_rig, projectiles, mask)
	await _test_haptics(player)

	if _failures.is_empty():
		print("ALL_MECHANICS_TESTS_PASSED")
		quit(0)
	else:
		push_error("FAILED TESTS (%d): %s" % [_failures.size(), ", ".join(_failures)])
		quit(1)


func _test_input_separation() -> void:
	for action in [&"ui_left", &"ui_right", &"ui_up", &"ui_down", &"ui_accept"]:
		for ev in InputMap.action_get_events(action):
			if ev is InputEventKey:
				_assert(ev.physical_keycode not in [KEY_W, KEY_A, KEY_S, KEY_D], "WASD leaked in " + String(action))
				_assert(ev.keycode != KEY_SPACE and ev.physical_keycode != KEY_SPACE, "Space leaked in " + String(action))


func _test_sensor_masks(player: Node) -> void:
	_assert(player.RightWall.collision_mask == 1, "RightWall mask must be 1")
	_assert(player.LeftWall.collision_mask == 1, "LeftWall mask must be 1")
	_assert(player.LedgeWallRay.collision_mask == 1, "LedgeWallRay mask must be 1")
	_assert(player.LedgeTopRay.collision_mask == 1, "LedgeTopRay mask must be 1")
	_assert(player.PoleCheck.collision_mask == 8, "PoleCheck mask must be 8")


func _test_coyote_and_buffers(player: Node) -> void:
	player.CanUseCoyoteTime = true
	player.ChangeMoveState(player.StateJump)
	_assert(player.CanUseCoyoteTime == false, "CoyoteTime must clear on JumpState.Enter")

	var ev := InputEventAction.new()
	ev.action = &"jump"
	ev.pressed = true
	player._UnhandledInput(ev)
	_assert(player.ConsumeJumpBuffer() == true, "Jump buffer should trigger once")
	_assert(player.ConsumeJumpBuffer() == false, "Jump buffer must clear after consume")


func _test_animation_crossfade_and_oneshot(player: CharacterBody3D, anim_tree: AnimationTree, playback: AnimationNodeStateMachinePlayback) -> void:
	var blend_tree := anim_tree.tree_root as AnimationNodeBlendTree
	var sm := blend_tree.get_node(&"Locomotion") as AnimationNodeStateMachine
	_assert(sm.has_transition(&"Idle", &"Jump"), "Idle -> Jump transition should be registered")
	var found_xfade := -1.0
	for idx in range(sm.get_transition_count()):
		if sm.get_transition_from(idx) == &"Idle" and sm.get_transition_to(idx) == &"Jump":
			found_xfade = sm.get_transition(idx).xfade_time
			break
	_assert(absf(found_xfade - 0.1) < 0.001, "Transition xfade_time must be 0.1s")

	var attack_shot := blend_tree.get_node(&"AttackShot") as AnimationNodeOneShot
	_assert(attack_shot.filter_enabled == true, "AttackShot must mask upper-body bones")
	var expected_upper := [
		^"%GeneralSkeleton:Spine", ^"%GeneralSkeleton:Chest", ^"%GeneralSkeleton:UpperChest",
		^"%GeneralSkeleton:Neck", ^"%GeneralSkeleton:Head",
		^"%GeneralSkeleton:LeftShoulder", ^"%GeneralSkeleton:LeftUpperArm", ^"%GeneralSkeleton:LeftLowerArm", ^"%GeneralSkeleton:LeftHand",
		^"%GeneralSkeleton:RightShoulder", ^"%GeneralSkeleton:RightUpperArm", ^"%GeneralSkeleton:RightLowerArm", ^"%GeneralSkeleton:RightHand",
		^"%GeneralSkeleton:index_04_leaf_l", ^"%GeneralSkeleton:index_04_leaf_r",
		^"%GeneralSkeleton:middle_04_leaf_l", ^"%GeneralSkeleton:middle_04_leaf_r",
		^"%GeneralSkeleton:pinky_04_leaf_l", ^"%GeneralSkeleton:pinky_04_leaf_r",
		^"%GeneralSkeleton:ring_04_leaf_l", ^"%GeneralSkeleton:ring_04_leaf_r",
		^"%GeneralSkeleton:thumb_04_leaf_l", ^"%GeneralSkeleton:thumb_04_leaf_r"
	]
	for bone_path in expected_upper:
		_assert(attack_shot.is_path_filtered(bone_path) == true, "Missing upper-body filter: " + String(bone_path))
	_assert(attack_shot.is_path_filtered(^"%GeneralSkeleton:Hips") == false, "Hips must remain unmasked for locomotion")
	_assert(attack_shot.is_path_filtered(^"%GeneralSkeleton:LeftUpperLeg") == false, "Legs must remain unmasked for locomotion")

	player.global_position = Vector3(0.0, 1.5, 0.0)
	player.ChangeMoveState(player.StateDash)
	await create_timer(0.02).timeout
	_assert(playback.get_current_node() == &"Dash", "Animation node mismatch for Dash")

	player.global_position = Vector3(0.0, 10.0, 0.0)
	player.ChangeMoveState(player.StateDive)
	await create_timer(0.02).timeout
	_assert(playback.get_current_node() == &"Dive", "Animation node mismatch for Dive")

	player.global_position = Vector3(0.0, 1.5, 0.0)
	await physics_frame
	player.ChangeMoveState(player.StateDiveRoll)
	await create_timer(0.02).timeout
	_assert(playback.get_current_node() == &"DiveRoll", "Animation node mismatch for DiveRoll")

	# Settle into Idle before testing AttackShot upper-body isolation against Hips
	player.ChangeMoveState(player.StateIdle)
	await create_timer(0.15).timeout
	var skel := player.get_node("Mannequin_F2/Armature/GeneralSkeleton") as Skeleton3D
	var hips_idx := skel.find_bone("Hips")
	var arm_idx := skel.find_bone("RightUpperArm")
	var hips_before := skel.get_bone_pose_rotation(hips_idx)
	var arm_before := skel.get_bone_pose_rotation(arm_idx)

	player.NotifyCardThrown()
	await create_timer(0.05).timeout
	_assert(anim_tree.get(&"parameters/AttackShot/active") == true, "AttackShot OneShot must activate on throw")

	# Verify bone filter isolates upper-body throw without pulling Hips out of Idle
	var arm_during := skel.get_bone_pose_rotation(arm_idx)
	var hips_during := skel.get_bone_pose_rotation(hips_idx)
	_assert(arm_during.angle_to(arm_before) > 0.05, "AttackShot must animate RightUpperArm")
	_assert(hips_during.angle_to(hips_before) < 0.01, "AttackShot must leave Hips pose unmasked for locomotion")

	# Rapid back-to-back throw near end of 1.33s clip must restart via Abort+Advance(0)+Fire so it stays active past 1.45s
	anim_tree.advance(1.20)
	player.NotifyCardThrown()
	anim_tree.advance(0.20)
	_assert(anim_tree.get(&"parameters/AttackShot/active") == true, "Rapid back-to-back AttackShot replay must restart and remain active past original clip end")


func _test_cooldowns(world: Node, player: CharacterBody3D) -> void:
	player.global_position = Vector3(0.0, 1.5, 0.0)
	await physics_frame

	player.ChangeMoveState(player.StateDash)
	player.ChangeMoveState(player.StateIdle)
	_assert(player.DashCooldownTimer > 0.0, "DashCooldownTimer must be set on Dash exit")

	# Direct PoleClimb entry with no pole present must bail to Air without side effects or cooldown
	var rej_states: Array[String] = []
	var rej_cb := func(state_name: String): rej_states.append(state_name)
	player.MoveStateChanged.connect(rej_cb)
	player.PoleGrabCooldown = 0.0
	player.CanUseCoyoteTime = true
	player.velocity = Vector3(0.0, -2.5, 0.0)
	player.ChangeMoveState(player.StatePoleClimb)
	_assert("Air" in rej_states and "PoleClimb" not in rej_states, "Rejected PoleClimb entry must transition to AirState")
	_assert(player.PoleGrabCooldown == 0.0 and player.CanUseCoyoteTime == true and absf(player.velocity.y - (-2.5)) < 0.001, "Rejected PoleClimb entry without pole must be side-effect-free")

	var pole := world.get_node("Pole") as Node3D
	var cd_pole_r := (player.PoleCheck.shape as SphereShape3D).radius
	var cd_cyl_r := ((pole.get_node("CollisionShape3D") as CollisionShape3D).shape as CylinderShape3D).radius
	player.global_position = Vector3(pole.global_position.x, pole.global_position.y + 1.5, pole.global_position.z + cd_pole_r + cd_cyl_r + 0.05)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	player.ChangeMoveState(player.StateIdle)
	_assert(player.PoleGrabCooldown > 0.0, "PoleGrabCooldown must be set on PoleClimb exit")

	# Direct LedgeGrab entry with no ledge present must bail to Air without side effects or cooldown
	rej_states.clear()
	player.global_position = Vector3(0.0, 1.5, 0.0)
	player.LedgeGrabCooldown = 0.0
	player.CanUseCoyoteTime = true
	player.velocity = Vector3(0.0, -2.5, 0.0)
	player.ChangeMoveState(player.StateLedgeGrab)
	player.MoveStateChanged.disconnect(rej_cb)
	_assert("Air" in rej_states and "LedgeGrab" not in rej_states, "Rejected LedgeGrab entry must transition to AirState")
	_assert(player.LedgeGrabCooldown == 0.0 and player.CanUseCoyoteTime == true and absf(player.velocity.y - (-2.5)) < 0.001, "Rejected LedgeGrab entry without ledge must be side-effect-free")

	player.DashCooldownTimer = 0.0
	player.WallRunCooldown = 0.0
	player.PoleGrabCooldown = 0.0
	player.LedgeGrabCooldown = 0.0


func _test_pole_orbit(world: Node, player: CharacterBody3D) -> void:
	var pole := world.get_node("Pole") as Node3D
	var pole_check_r := (player.PoleCheck.shape as SphereShape3D).radius
	var cyl_r := ((pole.get_node("CollisionShape3D") as CollisionShape3D).shape as CylinderShape3D).radius
	var grab_radius := pole_check_r + cyl_r + 0.05 # 0.85m: clears capsule(0.5)+pole(0.3) within max center reach 1.3m (0.3m cyl + 1.0m PoleCheck)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(pole.global_position.x, pole.global_position.y + 1.5, pole.global_position.z + grab_radius)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.PoleCheck.force_shapecast_update()
	_assert(player.PoleCheck.is_colliding(), "PoleCheck should detect Pole")

	# Gameplay TryClimbPole path from AirState: cooldown prevents re-grab; clear cooldown + move_forward enters PoleClimb
	var try_states: Array[String] = []
	var try_cb := func(state_name: String): try_states.append(state_name)
	player.MoveStateChanged.connect(try_cb)
	player.PoleGrabCooldown = 0.25
	player.velocity = Vector3.ZERO
	player.ChangeMoveState(player.StateAir)
	Input.action_press(&"move_forward")
	await physics_frame
	_assert("PoleClimb" not in try_states, "TryClimbPole must block re-grab while PoleGrabCooldown > 0")
	player.PoleGrabCooldown = 0.0
	await physics_frame
	Input.action_release(&"move_forward")
	player.MoveStateChanged.disconnect(try_cb)
	_assert("PoleClimb" in try_states, "AirState with move_forward held must enter PoleClimb via TryClimbPole when cooldown == 0")

	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(pole.global_position.x, pole.global_position.y + 1.5, pole.global_position.z + grab_radius)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	var start_pos := player.global_position
	Input.action_press(&"move_right")
	await physics_frame
	await physics_frame
	Input.action_release(&"move_right")
	_assert(player.global_position.distance_to(start_pos) > 0.01 and player.global_position.x > start_pos.x, "Velocity-driven pole orbit with move_right must move player right (+X)")

	# Release for a frame before rotating camera 180 deg, then re-press move_right (screen-right -> -X)
	await physics_frame
	var flipped_start_x := player.global_position.x
	player.CameraRig.get_node("SpringArm3D").rotation = Vector3(0.0, PI, 0.0)
	Input.action_press(&"move_right")
	await physics_frame
	await physics_frame
	Input.action_release(&"move_right")
	player.CameraRig.get_node("SpringArm3D").rotation = Vector3.ZERO
	_assert(player.global_position.x < flipped_start_x, "Camera-relative pole orbit with flipped camera must move player toward screen-right (-X)")

	# Self-contained opposite-sign deadzone re-press: explicitly set flipped camera, latch -1, then re-press at z=-0.03 (alignment=+0.035 opposite sign)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.CameraRig.get_node("SpringArm3D").rotation = Vector3(0.0, PI, 0.0)
	player.global_position = Vector3(pole.global_position.x, pole.global_position.y + 1.5, pole.global_position.z + grab_radius)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	Input.action_press(&"move_right")
	await physics_frame
	Input.action_release(&"move_right")
	# Geometry: offsetXZ=(+0.85, 0, -0.03), camRight=(-1, 0, 0), Up x offsetXZ ≈ (-0.03, 0, -0.85) -> dot ≈ +0.035 (< OrbitAlignmentThreshold=0.1)
	player.global_position = Vector3(pole.global_position.x + grab_radius, pole.global_position.y + 1.5, pole.global_position.z - 0.03)
	player.rotation = Vector3(0.0, PI * 0.5, 0.0) # Opposite-sign deadzone alignment (+0.035) inside |dot| < 0.1
	await physics_frame
	var dz_start_z := player.global_position.z
	Input.action_press(&"move_right")
	await physics_frame
	await physics_frame
	Input.action_release(&"move_right")
	player.CameraRig.get_node("SpringArm3D").rotation = Vector3.ZERO
	_assert(player.global_position.z > dz_start_z, "Opposite-sign deadzone re-press (+0.035) after -1 latch must preserve _orbitSign=-1 (+Z)")

	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0


func _test_pole_offset_and_exits(world: Node, player: CharacterBody3D) -> void:
	var pole := world.get_node("Pole") as Node3D
	var pole_check_r := (player.PoleCheck.shape as SphereShape3D).radius
	var cyl_r := ((pole.get_node("CollisionShape3D") as CollisionShape3D).shape as CylinderShape3D).radius
	var grab_radius := pole_check_r + cyl_r + 0.05

	# XZ-offset CollisionShape3D pole must orient toward and orbit symmetrically around shape world center
	var offset_pole := StaticBody3D.new()
	offset_pole.collision_layer = 8
	var offset_col := CollisionShape3D.new()
	var offset_cyl := CylinderShape3D.new()
	offset_cyl.height = 6.0
	offset_cyl.radius = 0.3
	offset_col.shape = offset_cyl
	offset_pole.position = Vector3(10.0, 20.0, 10.0)
	offset_col.position = Vector3(2.0, 0.0, -2.0) # Shape center = (12.0, 20.0, 8.0), Y span [17.0, 23.0]
	offset_pole.add_child(offset_col)
	world.add_child(offset_pole)
	player.global_position = Vector3(12.0, 20.0, 8.0 + grab_radius)
	player.rotation = Vector3(0.0, 1.0, 0.0)
	await physics_frame
	player.PoleCheck.force_shapecast_update()
	_assert(player.PoleCheck.is_colliding() and player.PoleCheck.get_collider(0) == offset_pole, "PoleCheck should detect XZ-offset pole shape")
	player.ChangeMoveState(player.StatePoleClimb)
	_assert(absf(player.rotation.y) < 0.05, "PoleClimb must orient toward CollisionShape3D XZ center, not body origin")

	var offset_start_xz := Vector2(player.global_position.x, player.global_position.z)
	Input.action_press(&"move_right")
	await physics_frame
	await physics_frame
	Input.action_release(&"move_right")
	var offset_right_xz := Vector2(player.global_position.x, player.global_position.z)
	_assert(offset_right_xz.distance_to(offset_start_xz) > 0.01 and offset_right_xz.x > offset_start_xz.x, "Offset pole orbit with move_right must move player right (+X)")
	_assert(absf(offset_right_xz.distance_to(Vector2(12.0, 8.0)) - grab_radius) < 0.08, "Offset pole orbit must preserve radius around shape center (12, 8)")

	Input.action_press(&"move_left")
	await physics_frame
	await physics_frame
	await physics_frame
	Input.action_release(&"move_left")
	var offset_left_xz := Vector2(player.global_position.x, player.global_position.z)
	_assert(offset_left_xz.x < offset_right_xz.x, "Offset pole orbit with move_left must move player left (-X)")

	# Descending off bottom of elevated pole (cylinder bottom y=17.0, contact lost below 17.0 - pole_check_r)
	var pole_exits: Array[String] = []
	var pole_exit_cb := func(state_name: String): pole_exits.append(state_name)
	player.MoveStateChanged.connect(pole_exit_cb)

	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(12.0, 17.0 - pole_check_r + 0.15, 8.0 + grab_radius)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	pole_exits.clear()
	_assert(player.PoleCheck.is_colliding(), "Player must start overlapping bottom of elevated pole before descending")
	Input.action_press(&"move_back")
	for _i in range(8):
		await physics_frame
		if "Air" in pole_exits:
			break
	Input.action_release(&"move_back")
	_assert("Air" in pole_exits, "Descending off bottom of pole must break PoleClimb into AirState")
	_assert(player.velocity.y < -5.0, "Descending off pole bottom must preserve downward velocity without upward pop")

	# Ascending off top of elevated pole (cylinder top y=23.0, contact lost above 23.0 + pole_check_r) must trigger top-out pop
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(12.0, 23.0 + pole_check_r - 0.15, 8.0 + grab_radius)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	pole_exits.clear()
	_assert(player.PoleCheck.is_colliding(), "Player must start overlapping top of elevated pole before climbing out")
	Input.action_press(&"move_forward")
	for _i in range(8):
		await physics_frame
		if "Air" in pole_exits:
			break
	Input.action_release(&"move_forward")
	_assert("Air" in pole_exits, "Climbing off top of pole must break PoleClimb into AirState")
	_assert(player.velocity.y > 4.0, "Climbing off pole top must grant upward top-out impulse")

	# Continuous held orbit across the screen-radial deadzone must sweep monotonically without limit-cycle jitter
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(12.0 + grab_radius, 20.0, 8.15)
	player.rotation = Vector3(0.0, PI * 0.5, 0.0) # Facing -X toward (12, 8); enters deadzone cleanly while orbiting
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	var prev_z := player.global_position.z
	var monotonic_z := true
	Input.action_press(&"move_right")
	for _i in range(15):
		await physics_frame
		if player.global_position.z >= prev_z:
			monotonic_z = false
		prev_z = player.global_position.z
	Input.action_release(&"move_right")
	_assert(monotonic_z and player.global_position.z < (8.0 - 0.1), "Held move_right orbit must sweep monotonically through radial deadzone onto -Z hemisphere (z=%.2f)" % player.global_position.z)

	# Near-center and near-threshold (0.049m perpendicular, 0.01m) entries must clamp speed <= RunSpeed and clear player+pole capsules
	var max_allowed_speed: float = player.RunSpeed + 0.1
	var player_cap_r := (player.get_node("CollisionShape3D").shape as CapsuleShape3D).radius
	var required_clear_r := offset_cyl.radius + player_cap_r # 0.3 + 0.5 = 0.80m true surface clearance
	for rel_offset in [Vector3(0.0, 0.0, 0.15), Vector3(0.0, 0.0, 0.01), Vector3(0.049, 0.0, 0.0)]:
		player.ChangeMoveState(player.StateIdle)
		player.PoleGrabCooldown = 0.0
		player.global_position = Vector3(12.0, 20.0, 8.0) + rel_offset
		player.rotation = Vector3.ZERO
		await physics_frame
		player.ChangeMoveState(player.StatePoleClimb)
		Input.action_press(&"move_right")
		await physics_frame
		_assert(Vector2(player.velocity.x, player.velocity.z).length() <= max_allowed_speed, "Near-center pole orbit (%s) must stay <= RunSpeed" % str(rel_offset))
		for _j in range(5):
			await physics_frame
		Input.action_release(&"move_right")
		var converged_r := Vector2(player.global_position.x - 12.0, player.global_position.z - 8.0).length()
		_assert(converged_r >= required_clear_r, "Near-center grab must clear pole+player radii (r=%.2f >= %.2f)" % [converged_r, required_clear_r])

	# Purely vertical climb (no orbit input) from near-center must also expand clear of pole mesh
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(12.0, 20.0, 8.01)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	Input.action_press(&"move_forward")
	for _j in range(6):
		await physics_frame
	Input.action_release(&"move_forward")
	var vertical_clear_r := Vector2(player.global_position.x - 12.0, player.global_position.z - 8.0).length()
	_assert(vertical_clear_r >= required_clear_r, "Near-center vertical climb without orbit must still clear pole+player radii (r=%.2f >= %.2f)" % [vertical_clear_r, required_clear_r])

	# Mid-pole loss of contact below top Y while holding move_forward must NOT grant a top-out impulse
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(12.0, 20.0, 8.0 + grab_radius)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	pole_exits.clear()
	Input.action_press(&"move_forward")
	await physics_frame
	offset_pole.position = Vector3(100.0, 20.0, 100.0)
	await physics_frame
	await physics_frame
	Input.action_release(&"move_forward")
	_assert("Air" in pole_exits and player.velocity.y <= 0.0, "Mid-pole contact loss below pole top must not grant upward top-out impulse")

	player.MoveStateChanged.disconnect(pole_exit_cb)
	player.ChangeMoveState(player.StateIdle)
	offset_pole.queue_free()
	player.PoleGrabCooldown = 0.0


func _test_pole_shapes(world: Node, player: CharacterBody3D) -> void:
	var pole_check_r := (player.PoleCheck.shape as SphereShape3D).radius
	var player_cap_r := (player.get_node("CollisionShape3D").shape as CapsuleShape3D).radius
	var pole_exits: Array[String] = []
	var pole_exit_cb := func(state_name: String): pole_exits.append(state_name)
	player.MoveStateChanged.connect(pole_exit_cb)

	# Tilted CapsuleShape3D pole top-Y discrimination: +45 deg around X (top sphere at z=9.06, y=21.06; exact top=21.56 vs old bug ~21.77)
	var tilt_cap_pole := StaticBody3D.new()
	tilt_cap_pole.collision_layer = 8
	var tilt_col := CollisionShape3D.new()
	var tilt_cap := CapsuleShape3D.new()
	tilt_cap.height = 4.0
	tilt_cap.radius = 0.5
	tilt_col.shape = tilt_cap
	tilt_cap_pole.position = Vector3(-12.0, 20.0, 8.0)
	tilt_col.rotation = Vector3(deg_to_rad(45.0), 0.0, 0.0)
	tilt_cap_pole.add_child(tilt_col)
	world.add_child(tilt_cap_pole)
	var exact_cap_top_y := 20.0 + cos(deg_to_rad(45.0)) * (2.0 - 0.5) + 0.5 # ≈ 21.56
	# Contact at z = 10.33 (sweep tip at z = 9.83, dz = 0.77 from z=9.06) breaks at y ≈ 21.70 (between 21.56 and buggy 21.77)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(-12.0, exact_cap_top_y + 0.02, 10.33)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	pole_exits.clear()
	player.PoleCheck.force_shapecast_update()
	_assert(player.PoleCheck.is_colliding(), "Player must overlap top of tilted capsule pole")
	Input.action_press(&"move_forward")
	for _i in range(8):
		await physics_frame
		if "Air" in pole_exits:
			break
	Input.action_release(&"move_forward")
	_assert("Air" in pole_exits and player.velocity.y > 4.0, "Tilted CapsuleShape3D top-out must trigger between exact Minkowski 21.56 and overestimate 21.77")
	tilt_cap_pole.queue_free()

	# BoxShape3D pole symmetry check: cardinal/corner clearance, non-square rectangle retention, and top-out impulse
	var box_pole := StaticBody3D.new()
	box_pole.collision_layer = 8
	var box_col := CollisionShape3D.new()
	var box_shape := BoxShape3D.new()
	box_shape.size = Vector3(0.6, 4.0, 0.6)
	box_col.shape = box_shape
	box_pole.position = Vector3(-20.0, 20.0, 8.0)
	box_pole.add_child(box_col)
	world.add_child(box_pole)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(-20.0, 20.0, 8.05)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	Input.action_press(&"move_right")
	for _j in range(6):
		await physics_frame
	Input.action_release(&"move_right")
	var box_clear_r := Vector2(player.global_position.x - (-20.0), player.global_position.z - 8.0).length()
	_assert(box_clear_r >= 0.3 + player_cap_r, "BoxShape3D pole orbit must converge outside box+player radii (r=%.2f)" % box_clear_r)

	# 45-deg corner diagonal on 0.6x0.6 box (corner dist = 0.3*sqrt(2) ≈ 0.424 -> min clear = 0.424 + 0.50 = 0.924m)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(-20.0 + 0.35, 20.0, 8.0 + 0.35)
	player.rotation = Vector3(0.0, deg_to_rad(45.0), 0.0)
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	for _j in range(4):
		await physics_frame
	var corner_clear_r := Vector2(player.global_position.x - (-20.0), player.global_position.z - 8.0).length()
	_assert(corner_clear_r >= 0.3 * sqrt(2.0) + player_cap_r, "BoxShape3D corner clearance must clear diagonal extent+capsule (r=%.3f)" % corner_clear_r)

	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(-20.0, 22.0 + pole_check_r - 0.15, 8.85)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	pole_exits.clear()
	Input.action_press(&"move_forward")
	for _i in range(8):
		await physics_frame
		if "Air" in pole_exits:
			break
	Input.action_release(&"move_forward")
	_assert("Air" in pole_exits and player.velocity.y > 4.0, "BoxShape3D pole top-out must trigger upward impulse")

	# Non-square rectangular 0.6x4.0x2.0 box: orbiting from long face (+Z, grabbed outside at 1.75m) toward narrow face (+X) must keep contact AND maintain >= capsule radius perpendicular surface distance at oblique angles
	box_shape.size = Vector3(0.6, 4.0, 2.0)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(-20.0, 20.0, 8.0 + 1.0 + player_cap_r + 0.25) # 1.75m (extra initial distance on long face)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	pole_exits.clear()
	player.PoleCheck.force_shapecast_update()
	_assert(player.PoleCheck.is_colliding(), "Player must overlap rectangular box on PoleClimb entry")
	var min_surface_dist := INF
	Input.action_press(&"move_right")
	for _j in range(18):
		await physics_frame
		var dx := maxf(0.0, absf(player.global_position.x - (-20.0)) - 0.3)
		var dz := maxf(0.0, absf(player.global_position.z - 8.0) - 1.0)
		min_surface_dist = minf(min_surface_dist, Vector2(dx, dz).length())
	Input.action_release(&"move_right")
	_assert("Air" not in pole_exits, "Orbiting around rectangular 0.6x2.0 box must track contour without dropping PoleCheck")
	_assert(min_surface_dist >= player_cap_r, "Oblique rounded-box orbit must clear capsule radius at every angle (min_dist=%.3f >= %.2f)" % [min_surface_dist, player_cap_r])
	box_pole.queue_free()

	# Tilted CylinderShape3D horizontal radius check: r=0.25, h=1.0, 45 deg around Z -> extent = 0.25 + 0.5*cos(45) ≈ 0.604, clearance threshold ≈ 1.104m
	var tilt_cyl_pole := StaticBody3D.new()
	tilt_cyl_pole.collision_layer = 8
	var tilt_cyl_col := CollisionShape3D.new()
	var tilt_cyl := CylinderShape3D.new()
	tilt_cyl.radius = 0.25
	tilt_cyl.height = 1.0
	tilt_cyl_col.shape = tilt_cyl
	tilt_cyl_pole.position = Vector3(-28.0, 20.0, 8.0)
	tilt_cyl_col.rotation = Vector3(0.0, 0.0, deg_to_rad(45.0))
	tilt_cyl_pole.add_child(tilt_cyl_col)
	world.add_child(tilt_cyl_pole)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0
	player.global_position = Vector3(-28.0, 20.0, 8.20)
	player.rotation = Vector3.ZERO
	await physics_frame
	player.ChangeMoveState(player.StatePoleClimb)
	Input.action_press(&"move_right")
	for _j in range(8):
		await physics_frame
	Input.action_release(&"move_right")
	var tilt_cyl_r := Vector2(player.global_position.x - (-28.0), player.global_position.z - 8.0).length()
	_assert(tilt_cyl_r >= 0.25 + 0.5 * cos(deg_to_rad(45.0)) + player_cap_r, "Tilted CylinderShape3D horizontal radius must expand clear of axial tilt (r=%.2f)" % tilt_cyl_r)
	tilt_cyl_pole.queue_free()

	player.MoveStateChanged.disconnect(pole_exit_cb)
	player.ChangeMoveState(player.StateIdle)
	player.PoleGrabCooldown = 0.0


func _test_wall_run_integrated_and_ceiling_exit(world: Node, player: CharacterBody3D, cam_rig: Node3D) -> void:
	var floor2 := world.get_node("Floor2") as Node3D
	var wall_surface_x := floor2.global_position.x - 0.5
	var wall_z := floor2.global_position.z

	# Failed WallRun entry (degenerate Vector3.Up normal) must be completely side-effect-free
	player.WallRunCooldown = 0.0
	player.CanUseCoyoteTime = true
	player.velocity = Vector3(0.0, -3.25, 0.0)
	player.WallNormal = Vector3.UP
	player.ChangeMoveState(player.StateWallRun)
	_assert(player.WallRunCooldown == 0.0, "Rejected WallRun entry must not apply WallRunCooldown")
	_assert(player.CanUseCoyoteTime == true, "Rejected WallRun entry must preserve CanUseCoyoteTime")
	_assert(absf(player.velocity.y - (-3.25)) < 0.001, "Rejected WallRun entry must preserve Velocity.Y")

	# Integrated WallRun against Floor2 wall (normal -X), player facing -Z so RightWall (+X) touches Floor2.
	player.WallRunCooldown = 0.0
	player.global_position = Vector3(wall_surface_x - 0.6, 5.0, wall_z)
	player.rotation = Vector3.ZERO
	cam_rig.get_node("SpringArm3D").rotation = Vector3.ZERO
	player.WallNormal = Vector3(-1, 0, 0)
	player.velocity = Vector3(0.0, 7.5, -18.0)
	player.ChangeMoveState(player.StateWallRun)
	_assert(player.velocity.y >= 7.49, "WallRunState.Enter must preserve upward jump momentum")

	# Drive integrated tick with MoveForward held, then buffer Jump and verify WallJump over real physics_frame.
	Input.action_press(&"move_forward")
	await physics_frame
	var jump_ev := InputEventAction.new()
	jump_ev.action = &"jump"
	jump_ev.pressed = true
	player._UnhandledInput(jump_ev)
	await physics_frame
	Input.action_release(&"move_forward")

	_assert(player.velocity.z < -10.0, "Integrated WallJump must preserve tangential wall-run speed")
	_assert(player.velocity.x < -1.0, "Integrated WallJump must push away from Floor2 (-X)")
	_assert(player.WallRunCooldown > 0.0, "WallRunCooldown must be set on WallJump exit")
	player.WallRunCooldown = 0.0

	# Inward-looking WallDive against Floor2 (camForward ≈ +X = -WallNormal) must still push outward (-X)
	player.WallRunCooldown = 0.0
	player.global_position = Vector3(wall_surface_x - 0.6, 5.0, wall_z)
	player.rotation = Vector3.ZERO
	player.WallNormal = Vector3(-1, 0, 0)
	player.velocity = Vector3(0.0, 2.0, -10.0)
	cam_rig.get_node("SpringArm3D").rotation = Vector3(0.0, -PI * 0.5, 0.0) # Yaw -90 deg -> forward is +X (into Floor2)
	player.ChangeMoveState(player.StateWallRun)
	var dive_ev := InputEventAction.new()
	dive_ev.action = &"dash"
	dive_ev.pressed = true
	player._UnhandledInput(dive_ev)
	await physics_frame
	_assert(player.velocity.x < -1.0, "Inward-looking WallDive must project away from wall (-X)")
	cam_rig.get_node("SpringArm3D").rotation = Vector3.ZERO
	player.WallRunCooldown = 0.0

	# Falling entry arrests fall at 0 without unearned upward pop
	player.global_position = Vector3(wall_surface_x - 0.6, 5.0, wall_z)
	player.WallNormal = Vector3(-1, 0, 0)
	player.velocity = Vector3(0.0, -6.0, -10.0)
	player.ChangeMoveState(player.StateWallRun)
	_assert(absf(player.velocity.y) < 0.001, "Falling WallRun entry must arrest Y at 0, not pop upward")

	# Ceiling collision during WallRun must exit to AirState via PostMoveUpdate
	var ceiling := StaticBody3D.new()
	var col := CollisionShape3D.new()
	var box := BoxShape3D.new()
	box.size = Vector3(6.0, 1.0, 6.0)
	col.shape = box
	ceiling.add_child(col)
	world.add_child(ceiling)
	ceiling.global_position = Vector3(wall_surface_x - 0.6, 6.45, wall_z)
	player.velocity = Vector3(0.0, 6.0, -10.0)
	var exited_to_air := [false]
	var conn := func(state_name: String):
		if state_name == "Air":
			exited_to_air[0] = true
	player.MoveStateChanged.connect(conn)
	await physics_frame
	await physics_frame
	player.MoveStateChanged.disconnect(conn)
	ceiling.queue_free()
	_assert(exited_to_air[0] == true, "Ceiling collision during WallRun must exit to AirState")
	player.WallRunCooldown = 0.0

	# Unrolled MovementBasis invariant under GameplayCamera roll
	cam_rig.GameplayCamera.rotation.z = deg_to_rad(25.0)
	var move_basis: Basis = cam_rig.MovementBasis
	_assert(absf(move_basis.y.dot(Vector3.UP)) > 0.99, "MovementBasis must remain unrolled")
	cam_rig.GameplayCamera.rotation.z = 0.0


func _test_dive_bonk_and_roll_buffers(world: Node, player: CharacterBody3D) -> void:
	var floor2 := world.get_node("Floor2") as Node3D
	var wall_surface_x := floor2.global_position.x - 0.5
	var wall_z := floor2.global_position.z

	# 1. Immediate close-range wall bonk on tick 1
	player.WallRunCooldown = 0.0
	player.global_position = Vector3(wall_surface_x - 0.4, 3.0, wall_z)
	player.velocity = Vector3(20.0, -2.0, 0.0)
	player.ChangeMoveState(player.StateDive)
	await physics_frame
	_assert(player.velocity.x < 10.0, "Immediate close-range wall bonk must trigger on tick 1")

	# 2. Roll-eligible dive (>= 0.05s) with Dash held + buffered consumes buffer cleanly
	var dash_ev := InputEventAction.new()
	dash_ev.action = &"dash"
	dash_ev.pressed = true
	Input.action_press(&"dash")
	player._UnhandledInput(dash_ev)
	player.global_position = Vector3(0.0, 2.05, 0.0)
	player.velocity = Vector3.ZERO
	player.ChangeMoveState(player.StateDive)
	for _i in range(5):
		await physics_frame
		if player.is_on_floor():
			break
	_assert(player.is_on_floor(), "Roll-eligible dive should land within 5 frames")
	_assert(player.ConsumeDashBuffer() == false, "Dash buffer must be consumed on roll-eligible Dive landing")
	Input.action_release(&"dash")

	# 3. Sub-50ms dive landing (< MinDiveTimeForRoll = 0.05s at default 60 Hz physics) does NOT eat a fresh Dash buffer
	player.global_position = Vector3(0.0, 1.58, 0.0) # 0.08m above floor top -> lands in 1 physics tick at 60 Hz (~0.017s < 0.05s)
	player.velocity = Vector3.ZERO
	player.ChangeMoveState(player.StateDive)
	player._UnhandledInput(dash_ev)
	await physics_frame
	_assert(player.is_on_floor(), "Sub-50ms dive should land in 1 tick")
	_assert(player.ConsumeDashBuffer() == true, "Sub-50ms dive landing must preserve fresh Dash buffer")


func _test_ledge_grab_and_slide_hop(world: Node, player: CharacterBody3D) -> void:
	# Temporary ledge block isolated high above Main floor: front wall at z = -1.0 (normal +Z), top at y = 20.3
	var ledge := StaticBody3D.new()
	var col := CollisionShape3D.new()
	var box := BoxShape3D.new()
	box.size = Vector3(4.0, 2.0, 2.0)
	col.shape = box
	ledge.add_child(col)
	world.add_child(ledge)
	ledge.global_position = Vector3(0.0, 19.3, -2.0)

	# 1. Slope rejection: tilt -45 deg around X so +Z face leans back (normal.y ≈ 0.707 > MaxWallNormalY = 0.3)
	ledge.rotation = Vector3(deg_to_rad(-45.0), 0.0, 0.0)
	await physics_frame
	var seen_states: Array[String] = []
	var move_cb := func(state_name: String): seen_states.append(state_name)
	player.MoveStateChanged.connect(move_cb)

	player.LedgeGrabCooldown = 0.0
	player.global_position = Vector3(0.0, 20.0, -0.35)
	player.rotation = Vector3.ZERO
	player.velocity = Vector3(0.0, -2.0, 0.0)
	player.ChangeMoveState(player.StateAir)
	await physics_frame
	await physics_frame
	_assert("LedgeGrab" not in seen_states, "Sloped surface (> MaxWallNormalY) must be rejected by TryGrabLedge")

	# 2. Valid ledge grab with skewed facing -> aligns into -WallNormal (+Z normal => facing -Z / rot.y ≈ 0), then climb up
	ledge.rotation = Vector3.ZERO
	await physics_frame
	seen_states.clear()
	player.LedgeGrabCooldown = 0.0
	player.global_position = Vector3(0.0, 20.0, -0.35)
	player.rotation = Vector3(0.0, 0.25, 0.0)
	player.velocity = Vector3(0.0, -2.0, 0.0)
	player.ChangeMoveState(player.StateIdle)
	player.ChangeMoveState(player.StateAir)
	await physics_frame
	await physics_frame
	_assert("LedgeGrab" in seen_states, "Vertical ledge while falling must enter LedgeGrabState")
	_assert(absf(player.rotation.y) < 0.05, "LedgeGrabState.Enter must align player facing into -WallNormal")

	Input.action_press(&"move_forward")
	await physics_frame
	Input.action_release(&"move_forward")
	_assert(player.velocity.y > 4.0 and player.velocity.z < -2.0, "Ledge climb-up must propel upward and forward (-Z)")

	# 3. Drop-down exit clears state with cooldown
	player.LedgeGrabCooldown = 0.0
	player.global_position = Vector3(0.0, 20.0, -0.35)
	player.rotation = Vector3.ZERO
	player.WallNormal = Vector3(0.0, 0.0, 1.0)
	player.ChangeMoveState(player.StateLedgeGrab)
	Input.action_press(&"move_back")
	await physics_frame
	Input.action_release(&"move_back")
	_assert(player.LedgeGrabCooldown > 0.0, "Ledge drop-down must apply LedgeGrabCooldown")

	# 4. Jump-back exit propels backward (+Z) and upward
	player.LedgeGrabCooldown = 0.0
	player.global_position = Vector3(0.0, 20.0, -0.35)
	player.rotation = Vector3.ZERO
	player.WallNormal = Vector3(0.0, 0.0, 1.0)
	player.ChangeMoveState(player.StateLedgeGrab)
	var jump_ev := InputEventAction.new()
	jump_ev.action = &"jump"
	jump_ev.pressed = true
	player._UnhandledInput(jump_ev)
	await physics_frame
	_assert(player.velocity.y > 4.0 and player.velocity.z > 2.0, "Ledge jump-back must propel upward and away (+Z)")

	# 5. A jump buffered before the grab must not fire the jump-back
	player.LedgeGrabCooldown = 0.0
	player.global_position = Vector3(0.0, 20.0, -0.35)
	player.rotation = Vector3.ZERO
	player.WallNormal = Vector3(0.0, 0.0, 1.0)
	player._UnhandledInput(jump_ev)
	player.ChangeMoveState(player.StateLedgeGrab)
	await physics_frame
	_assert(player.velocity.length() < 0.01, "Jump buffered before a ledge grab must not launch the player")

	player.MoveStateChanged.disconnect(move_cb)
	ledge.queue_free()

	# 5. Grounded Dash -> DiveRoll slide-hop -> Jump chain
	seen_states.clear()
	player.MoveStateChanged.connect(move_cb)
	player.DashCooldownTimer = 0.0
	player.global_position = Vector3(0.0, 1.5, 0.0)
	player.rotation = Vector3.ZERO
	player.velocity = Vector3.ZERO
	player.ChangeMoveState(player.StateIdle)
	await physics_frame # Ground on Floor
	player.ChangeMoveState(player.StateDash)
	await physics_frame
	var dash_ev := InputEventAction.new()
	dash_ev.action = &"dash"
	dash_ev.pressed = true
	player._UnhandledInput(dash_ev)
	await physics_frame
	_assert("DiveRoll" in seen_states, "Buffered dash while grounded in DashState must enter DiveRollState")
	player._UnhandledInput(jump_ev)
	await physics_frame
	_assert("Jump" in seen_states and player.velocity.y > 4.0, "Buffered jump while grounded in DiveRollState must slide-hop into JumpState")
	player.MoveStateChanged.disconnect(move_cb)
	player.DashCooldownTimer = 0.0


func _test_camera_clamps(cam_rig: Node3D) -> void:
	var spring_arm := cam_rig.get_node("SpringArm3D") as SpringArm3D
	Input.mouse_mode = Input.MOUSE_MODE_CAPTURED

	var down_motion := InputEventMouseMotion.new()
	down_motion.relative = Vector2(0, 100000)
	cam_rig._UnhandledInput(down_motion)
	var min_pitch := rad_to_deg(spring_arm.rotation.x)
	_assert(min_pitch >= cam_rig.MinVerticalAngle - 0.01 and min_pitch <= cam_rig.MaxVerticalAngle + 0.01, "Min pitch clamp failed")

	var up_motion := InputEventMouseMotion.new()
	up_motion.relative = Vector2(0, -100000)
	cam_rig._UnhandledInput(up_motion)
	var max_pitch := rad_to_deg(spring_arm.rotation.x)
	_assert(max_pitch >= cam_rig.MinVerticalAngle - 0.01 and max_pitch <= cam_rig.MaxVerticalAngle + 0.01, "Max pitch clamp failed")

	var wheel_up := InputEventAction.new()
	wheel_up.action = &"wheel_up"
	wheel_up.pressed = true
	for _i in range(30):
		cam_rig._UnhandledInput(wheel_up)
	_assert(spring_arm.spring_length >= cam_rig.MinSpringLength - 0.001, "Zoom min clamp failed")

	var wheel_down := InputEventAction.new()
	wheel_down.action = &"wheel_down"
	wheel_down.pressed = true
	for _i in range(40):
		cam_rig._UnhandledInput(wheel_down)
	_assert(spring_arm.spring_length <= cam_rig.MaxSpringLength + 0.001, "Zoom max clamp failed")


func _test_attack_clearance_hand_switch_and_in_flight_hit(world: Node, player: CharacterBody3D, cam_rig: Node3D, projectiles: Node, mask: CharacterBody3D) -> void:
	var spring_arm := cam_rig.get_node("SpringArm3D") as SpringArm3D
	var floor2 := world.get_node("Floor2") as Node3D
	var wall_surface_x := floor2.global_position.x - 0.5
	var wall_z := floor2.global_position.z

	# 1. Straight-down (-85 deg min clamp) throw checks downward aim
	player.global_position = Vector3(0.0, 6.0, 0.0)
	player.rotation = Vector3.ZERO
	await physics_frame
	spring_arm.rotation = Vector3(deg_to_rad(-85.0), 0.0, 0.0)
	player.ChangeActionState(player.StateActionIdle)
	player.ChangeActionState(player.StateAttack)
	await process_frame
	_assert(projectiles.get_child_count() >= 1, "AttackState must spawn card under Projectiles")
	if projectiles.get_child_count() >= 1:
		var card := projectiles.get_child(projectiles.get_child_count() - 1) as RigidBody3D
		_assert(card.linear_velocity.y < -30.0, "Steep downward throw must aim downward (y < -30)")
		card.queue_free()
	await physics_frame

	# 2. Flush front-wall spawn clearance against Floor2 wall
	player.global_position = Vector3(wall_surface_x - 0.55, 3.0, wall_z)
	player.rotation = Vector3(0.0, -PI * 0.5, 0.0) # -Z facing +X into Floor2
	spring_arm.rotation = Vector3(0.0, -PI * 0.5, 0.0)
	cam_rig.SyncToTarget()
	await physics_frame
	player.ChangeActionState(player.StateActionIdle)
	player.ChangeActionState(player.StateAttack)
	await process_frame
	_assert(projectiles.get_child_count() >= 1, "Flush wall card should spawn")
	if projectiles.get_child_count() >= 1:
		var wall_card := projectiles.get_child(projectiles.get_child_count() - 1) as Node3D
		_assert(wall_card.global_position.x < wall_surface_x, "Spawn clearance must keep card on player side of flush wall")
	for _i in range(4):
		await physics_frame
	_assert(projectiles.get_child_count() == 0, "Flush wall card must impact wall and free itself")

	# 3. RightWall blocked -> SelectHandSpawnPoint switches to LeftHandPos (-X side) in same tick
	player.global_position = Vector3(wall_surface_x - 0.6, 3.0, wall_z)
	player.rotation = Vector3.ZERO # -Z forward, RightWall (+X) faces Floor2
	spring_arm.rotation = Vector3.ZERO
	cam_rig.SyncToTarget()
	await physics_frame
	player.ChangeActionState(player.StateActionIdle)
	player.ChangeActionState(player.StateAttack)
	await process_frame
	if projectiles.get_child_count() >= 1:
		var left_card := projectiles.get_child(projectiles.get_child_count() - 1) as Node3D
		_assert(left_card.global_position.x < player.global_position.x, "Blocked RightWall must spawn card from LeftHandPos")
		left_card.queue_free()
	await physics_frame

	# 4. Real in-flight CardProjectile + behind-player occlusion guard across -18 deg, -85 deg, and +45 deg pitches
	var damaged_count := [0]
	var died_count := [0]
	var damaged_cb := func(_a, _c, _m): damaged_count[0] += 1
	var died_cb := func(): died_count[0] += 1
	mask.Damaged.connect(damaged_cb)
	mask.Died.connect(died_cb)

	var behind_mask := load("res://FloatingMask.tscn").instantiate() as CharacterBody3D
	player.get_parent().add_child(behind_mask)
	player.global_position = mask.global_position + Vector3(0.0, 0.0, 4.0)
	behind_mask.global_position = player.global_position + Vector3(0.0, 0.6, 1.8)
	player.rotation = Vector3.ZERO
	spring_arm.rotation = Vector3(deg_to_rad(-18.0), 0.0, 0.0)
	var attack_ev := InputEventAction.new()
	attack_ev.action = &"attack"
	attack_ev.pressed = true
	player.ChangeActionState(player.StateActionIdle)
	player._UnhandledInput(attack_ev)
	for _i in range(15):
		await physics_frame
		if damaged_count[0] > 0:
			break
	_assert(damaged_count[0] == 1 and mask.CurrentHealth == 20.0, "In-flight CardProjectile must hit target in front without occlusion from enemy behind player")
	mask.Damaged.disconnect(damaged_cb)

	# Verify +45 deg and -85 deg behind-player non-occlusion as well
	for pitch_deg in [45.0, -85.0]:
		var dir_forward := Vector3(0.0, sin(deg_to_rad(pitch_deg)), -cos(deg_to_rad(pitch_deg)))
		spring_arm.rotation = Vector3(deg_to_rad(pitch_deg), 0.0, 0.0)
		cam_rig.SyncToTarget()
		behind_mask.global_position = cam_rig.global_position - dir_forward * 1.5
		await physics_frame
		player.ChangeActionState(player.StateActionIdle)
		player.ChangeActionState(player.StateAttack)
		await process_frame
		if projectiles.get_child_count() >= 1:
			var p_card := projectiles.get_child(projectiles.get_child_count() - 1) as RigidBody3D
			_assert(p_card.linear_velocity.dot(dir_forward) > 0.0, "At pitch %.0f deg, behind-player enemy must not reverse card velocity" % pitch_deg)
			p_card.queue_free()
		await physics_frame
	behind_mask.queue_free()

	# 4b. Attack combo follow-up buffering inside the 0.2s attack window
	var thrown_count := [0]
	var throw_conn := func(): thrown_count[0] += 1
	player.CardThrown.connect(throw_conn)
	player.global_position = Vector3(0.0, 1.5, 0.0)
	spring_arm.rotation = Vector3.ZERO
	player.ChangeActionState(player.StateActionIdle)
	player.ChangeActionState(player.StateAttack) # Throw #1
	await physics_frame
	player._UnhandledInput(attack_ev) # Buffered early inside 0.2s window -> must fire Throw #2 cleanly at ~0.2s
	await create_timer(0.30).timeout
	player.CardThrown.disconnect(throw_conn)
	_assert(thrown_count[0] >= 2, "Early buffered attack inside 0.2s AttackState must queue follow-up throw")

	# Null CardScene must immediately bail back to ActionIdle (both direct and via _UnhandledInput -> ActionIdleState)
	var orig_card_scene: PackedScene = player.CardScene
	var action_states: Array[String] = []
	var action_cb := func(state_name: String): action_states.append(state_name)
	player.ActionStateChanged.connect(action_cb)
	player.CardScene = null
	player.ChangeActionState(player.StateActionIdle)
	player.ChangeActionState(player.StateAttack)
	_assert(not action_states.is_empty() and action_states.back() == "ActionIdle", "Null CardScene must revert immediately to ActionIdle")
	action_states.clear()
	player._UnhandledInput(attack_ev)
	await physics_frame
	await physics_frame
	_assert(action_states.is_empty(), "Null CardScene buffered attack in ActionIdle must not transition to AttackState")
	_assert(player.ConsumeAttackBuffer() == false, "Null CardScene buffered attack must consume the attack buffer")
	player.ActionStateChanged.disconnect(action_cb)
	player.CardScene = orig_card_scene

	# 5. Steep -85 deg pitch preserves camera yaw for forward movement
	player.global_position = Vector3(0.0, 1.5, 0.0)
	await physics_frame
	spring_arm.rotation = Vector3(deg_to_rad(-85.0), PI * 0.5, 0.0) # Yaw +90 deg -> forward is -X
	Input.action_press(&"move_forward")
	player.ChangeMoveState(player.StateWalk)
	await physics_frame
	Input.action_release(&"move_forward")
	_assert(player.velocity.x < -5.0, "Steep -85 deg camera pitch must preserve yaw for MoveForward (-X)")

	# 6. Steep vertical LookAt guard + death signal
	player.global_position = mask.global_position + Vector3(0.02, 5.0, 0.0)
	await physics_frame
	mask.TakeDamage(25.0)
	mask.Died.disconnect(died_cb)
	_assert(died_count[0] == 1 and mask.CurrentHealth == 0.0, "FloatingMask Died signal/clamp failed")


func _test_gamepad_bindings(player: Node) -> void:
	# Every gameplay verb must stay reachable on a pad
	for action in [&"jump", &"dash", &"attack", &"reset", &"wheel_up", &"wheel_down", &"move_forward", &"camera_left"]:
		var has_pad := false
		for ev in InputMap.action_get_events(action):
			if ev is InputEventJoypadButton or ev is InputEventJoypadMotion:
				has_pad = true
		_assert(has_pad, "Action %s must have a gamepad binding" % action)

	# Pad B is Dash; it must not also be ui_cancel, which releases the mouse
	for ev in InputMap.action_get_events(&"ui_cancel"):
		_assert(not (ev is InputEventJoypadButton and ev.button_index == JOY_BUTTON_B), "ui_cancel must not share pad B with Dash")

	# One analog trigger pull is one throw, however many motion steps it reports
	var trigger := InputEventJoypadMotion.new()
	trigger.axis = JOY_AXIS_TRIGGER_RIGHT
	trigger.axis_value = 0.5
	player._UnhandledInput(trigger)
	_assert(player.ConsumeAttackBuffer() == true, "Trigger pull must buffer an attack")
	trigger.axis_value = 1.0
	player._UnhandledInput(trigger)
	_assert(player.ConsumeAttackBuffer() == false, "Further trigger travel must not buffer a second attack")
	trigger.axis_value = 0.0
	player._UnhandledInput(trigger)
	trigger.axis_value = 1.0
	player._UnhandledInput(trigger)
	_assert(player.ConsumeAttackBuffer() == true, "Trigger must re-arm after release")
	trigger.axis_value = 0.0
	player._UnhandledInput(trigger)


func _test_haptics(player: CharacterBody3D) -> void:
	var haptics := player.get_node("Haptics")
	var pad := 5

	# Settle on the floor so no landing pulse leaks into the mix assertions
	player.ChangeMoveState(player.StateIdle)
	player.velocity = Vector3.ZERO
	player.global_position = Vector3(0.0, 1.5, 0.0)
	for _i in range(20):
		await physics_frame
	_assert(haptics.LastWeak == 0.0 and haptics.LastStrong == 0.0, "Haptics must be silent while standing still")

	# 1. Overlapping pulses mix by per-motor max (never a sum), then expire on their own
	haptics.Pulse(0.25, 0.75, 0.1)
	haptics.Pulse(0.5, 0.125, 0.1)
	await physics_frame
	_assert(is_equal_approx(haptics.LastWeak, 0.5) and is_equal_approx(haptics.LastStrong, 0.75), "Overlapping pulses must mix by per-motor max (weak=%.3f strong=%.3f)" % [haptics.LastWeak, haptics.LastStrong])
	for _i in range(12):
		await physics_frame
	_assert(haptics.LastWeak == 0.0 and haptics.LastStrong == 0.0, "Pulses must expire without an explicit stop")

	# 2. Intensity scales output and 0 turns vibration off
	haptics.Intensity = 0.5
	haptics.Pulse(1.0, 1.0, 0.05)
	await physics_frame
	_assert(is_equal_approx(haptics.LastStrong, 0.5), "Intensity must scale vibration (strong=%.3f)" % haptics.LastStrong)
	haptics.Intensity = 1.0
	for _i in range(6):
		await physics_frame

	# 3. Only a pad that produced input is driven; keyboard input hands control back
	var pad_ev := InputEventJoypadButton.new()
	pad_ev.device = pad
	pad_ev.button_index = JOY_BUTTON_A
	pad_ev.pressed = true
	haptics._Input(pad_ev)
	haptics.Pulse(0.5, 0.75, 0.05)
	await physics_frame
	_assert(Input.get_joy_vibration_strength(pad).is_equal_approx(Vector2(0.5, 0.75)), "Pulse must reach the pad that last sent input (got %s)" % str(Input.get_joy_vibration_strength(pad)))
	_assert(Input.get_joy_vibration_duration(pad) > 0.0, "Vibration must be sent as an expiring lease, never duration 0")
	var key_ev := InputEventKey.new()
	key_ev.keycode = KEY_W
	key_ev.pressed = true
	haptics._Input(key_ev)
	Input.stop_joy_vibration(pad)
	haptics.Pulse(1.0, 1.0, 0.05)
	await physics_frame
	_assert(Input.get_joy_vibration_strength(pad) == Vector2.ZERO, "Keyboard players must not get vibration on an idle pad")
	for _i in range(6):
		await physics_frame

	# 4. Landing strength scales with impact speed: a long fall is heavier than a short hop
	var landing_strong: Array[float] = []
	for drop_height: float in [2.0, 14.0]:
		player.ChangeMoveState(player.StateAir)
		player.velocity = Vector3.ZERO
		player.global_position = Vector3(0.0, 1.0 + drop_height, 0.0)
		var peak := 0.0
		for _i in range(140):
			await physics_frame
			peak = maxf(peak, haptics.LastStrong)
			if player.is_on_floor() and peak > 0.0:
				break
		landing_strong.append(peak)
	_assert(landing_strong[0] > 0.0 and landing_strong[1] > landing_strong[0], "Landing vibration must scale with fall speed (short=%.3f long=%.3f)" % [landing_strong[0], landing_strong[1]])
