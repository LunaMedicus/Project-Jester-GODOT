extends MeshInstance3D
## Visual-only hover bobbing and Tween hit-flash for FloatingMask.
## Keeps physics/AI in FloatingMask.cs while delegating juice/animation to GDScript.

@export var bob_amplitude: float = 0.15
@export var bob_speed: float = 3.0

var _elapsed: float = 0.0
var _base_y: float = 0.0
var _hit_tween: Tween
var _material: StandardMaterial3D
var _base_color: Color = Color(1.0, 1.0, 0.0, 1.0)
var _enemy: Node


func _ready() -> void:
	_base_y = position.y

	# Duplicate material per instance so hit flashes don't tint every mask.
	var active_mat := get_active_material(0)
	if active_mat is StandardMaterial3D:
		_material = active_mat.duplicate() as StandardMaterial3D
		_base_color = _material.albedo_color
		set_surface_override_material(0, _material)

	_enemy = get_parent()
	if _enemy != null and _enemy.has_signal(&"Damaged") and not _enemy.is_connected(&"Damaged", _on_damaged):
		_enemy.connect(&"Damaged", _on_damaged)


func _exit_tree() -> void:
	if _enemy != null and is_instance_valid(_enemy) and _enemy.is_connected(&"Damaged", _on_damaged):
		_enemy.disconnect(&"Damaged", _on_damaged)


func _process(delta: float) -> void:
	_elapsed += delta
	position.y = _base_y + sin(_elapsed * bob_speed) * bob_amplitude


func _on_damaged(_amount: float, _current_health: float, _max_health: float) -> void:
	if _hit_tween != null and _hit_tween.is_valid():
		_hit_tween.kill()

	scale = Vector3(1.25, 0.8, 1.25)
	_hit_tween = create_tween().set_parallel(true)
	_hit_tween.tween_property(self, ^"scale", Vector3.ONE, 0.18).set_trans(Tween.TRANS_ELASTIC).set_ease(Tween.EASE_OUT)

	if _material != null:
		_material.albedo_color = Color(1.0, 0.25, 0.25, 1.0)
		_hit_tween.tween_property(_material, ^"albedo_color", _base_color, 0.18)
