extends CanvasLayer
## Lightweight HUD for aiming crosshair and event-driven state feedback.
## Uses GDScript for native Control/Tween ergonomics and zero C# marshaling per frame.

@export var player_path: NodePath = ^"../Player"

var _state_label: Label
var _crosshair: Control
var _pulse_tween: Tween
var _current_move := "Idle"
var _current_action := "ActionIdle"


func _ready() -> void:
	_build_ui()
	var player := get_node_or_null(player_path)
	if player == null:
		player = get_tree().get_first_node_in_group(&"Player")
	if player != null:
		if player.has_signal(&"MoveStateChanged"):
			player.connect(&"MoveStateChanged", _on_move_state_changed)
		if player.has_signal(&"ActionStateChanged"):
			player.connect(&"ActionStateChanged", _on_action_state_changed)
		if player.has_signal(&"CardThrown"):
			player.connect(&"CardThrown", _on_card_thrown)


func _build_ui() -> void:
	var root := Control.new()
	root.set_anchors_preset(Control.PRESET_FULL_RECT)
	root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(root)

	# Center aiming dot
	_crosshair = Control.new()
	_crosshair.set_anchors_preset(Control.PRESET_CENTER)
	_crosshair.custom_minimum_size = Vector2.ZERO
	_crosshair.pivot_offset = Vector2.ZERO
	_crosshair.mouse_filter = Control.MOUSE_FILTER_IGNORE
	root.add_child(_crosshair)

	var dot := ColorRect.new()
	dot.color = Color(1.0, 1.0, 1.0, 0.85)
	dot.size = Vector2(6, 6)
	dot.position = Vector2(-3, -3)
	dot.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_crosshair.add_child(dot)

	# Minimal state & controls readout
	_state_label = Label.new()
	_state_label.position = Vector2(16, 16)
	_state_label.add_theme_font_size_override(&"font_size", 14)
	_state_label.text = _format_status()
	root.add_child(_state_label)


func _on_move_state_changed(state_name: String) -> void:
	_current_move = state_name
	_state_label.text = _format_status()


func _on_action_state_changed(state_name: String) -> void:
	_current_action = state_name
	_state_label.text = _format_status()


func _on_card_thrown() -> void:
	if _crosshair == null:
		return
	if _pulse_tween != null and _pulse_tween.is_valid():
		_pulse_tween.kill()
	_crosshair.scale = Vector2(1.7, 1.7)
	_pulse_tween = create_tween()
	_pulse_tween.tween_property(_crosshair, ^"scale", Vector2.ONE, 0.14).set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_OUT)


func _format_status() -> String:
	return "Move: %s  |  Action: %s\nWASD Move | Shift Walk | Space Jump | Q Dash/Dive | E/RMB Throw | R Reset\nPad: LS Move | RS Look | LB/A Jump | RB/B Dash/Dive | RT/X Throw | D-pad Zoom | View Reset" % [_current_move, _current_action]
