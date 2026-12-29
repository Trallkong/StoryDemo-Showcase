## Excerpt from StoryDemo: portable GDScript helper for resetting DLSS temporal
## history on explicit camera cuts (1st/3rd-person view switch behind a fade,
## vehicle camera hand-off, cutscene priority switches).
##
## Always access `LatencyUpscaling` through `Engine` so the script still parses
## cleanly on platforms or export presets where the Windows Vulkan GDExtension
## is absent.
extends Node

const SINGLETON_NAME := "LatencyUpscaling"


func _reset_dlss_history() -> void:
	if Engine.has_singleton(SINGLETON_NAME):
		Engine.get_singleton(SINGLETON_NAME).reset_dlss_history()


# Example usage sites in StoryDemo:
# 1. PlayerCameraController:
#    - end of `_apply_view_switch(next_third_person)`
#    - end of `activate(sync_rotation_from_target)`
# 2. CarCameraController:
#    - end of `activate(snap_behind)`, `deactivate()`, and `snap_behind_target()`
# 3. Cutscene director:
#    - immediately after each `camera_N.set_priority(...)` hard cut
