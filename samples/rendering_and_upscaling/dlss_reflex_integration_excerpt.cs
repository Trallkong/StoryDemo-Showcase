// Excerpt from StoryDemo: safe cross-platform C# integration with the
// `godot-latency-upscaling` GDExtension singleton (`LatencyUpscaling`).
//
// Because the GDExtension targets Windows x86_64 Vulkan only, scripts never
// reference a typed global symbol directly. Guarding every call with
// `Engine.HasSingleton("LatencyUpscaling")` keeps compilation and scene loading
// intact on other platforms or in exports that exclude the addon.
using Godot;

public partial class DlssReflexIntegrationExcerpt : CanvasLayer
{
	private const string SingletonName = "LatencyUpscaling";

	[Export] public float UpdateInterval = 0.2f;

	private float _elapsed;

	public override void _Process(double delta)
	{
		if (!Visible)
		{
			return;
		}

		_elapsed += (float)delta;
		if (UpdateInterval <= 0.0f || _elapsed >= UpdateInterval)
		{
			_elapsed = 0.0f;
			UpdateLatencyUpscalingEntries();
		}
	}

	private void UpdateLatencyUpscalingEntries()
	{
		if (Engine.HasSingleton(SingletonName))
		{
			GodotObject lu = Engine.GetSingleton(SingletonName);
			string dlssStatus = lu.Call("get_dlss_status").AsString();
			string reflexStatus = lu.Call("get_reflex_status").AsString();
			Vector2I renderSize = lu.Call("get_render_size").AsVector2I();
			Vector2I targetSize = lu.Call("get_target_size").AsVector2I();

			SetEntry("DLSS", dlssStatus);
			SetEntry("Reflex", reflexStatus);
			if (renderSize.X > 0 && targetSize.X > 0)
			{
				SetEntry("Render", $"{renderSize.X}x{renderSize.Y} -> {targetSize.X}x{targetSize.Y}");
			}
			else
			{
				RemoveEntry("Render");
			}
		}
		else
		{
			SetEntry("DLSS", "extension not loaded");
			RemoveEntry("Reflex");
			RemoveEntry("Render");
		}
	}

	/// <summary>
	/// Explicitly clears DLSS temporal history after short teleports,
	/// fade-masked cuts, or instant camera repositions.
	/// </summary>
	public static void ResetDlssHistory()
	{
		if (Engine.HasSingleton(SingletonName))
		{
			Engine.GetSingleton(SingletonName).Call("reset_dlss_history");
		}
	}

	// Stubs representing the host DebugOverlay label dictionary methods.
	private void SetEntry(string key, string value) { }
	private void RemoveEntry(string key) { }
}
