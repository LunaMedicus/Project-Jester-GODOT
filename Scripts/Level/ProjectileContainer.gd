extends Node3D
## Scene-scoped container for spawned projectiles so level reloads clean them up automatically.


func _ready() -> void:
	add_to_group(&"ProjectileContainer")
