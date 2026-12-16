using Godot;
using System.Collections.Generic;

/// <summary>
/// Sanitized sample of an async threaded chunk-streaming manager for Godot 4.8 (.NET/C#).
/// Demonstrates background ResourceLoader.LoadThreadedRequest/GetStatus polling,
/// scene caching, deferred mounting, and explicit chunk unloading.
/// </summary>
[GlobalClass]
public partial class WorldChunkManager : Node
{
	[Export] public Node3D ChunksContainer { get; set; }
	[Export] public Godot.Collections.Dictionary<string, string> ChunkPaths { get; set; } = new();
	[Export] public string InitialChunkId { get; set; } = "zone_01";
	[Export] public NodePath PreplacedInitialChunkPath { get; set; }
	[Export] public bool DebugLog { get; set; } = true;

	[Signal]
	public delegate void ChunkLoadedEventHandler(string chunkId, Node3D instance);

	[Signal]
	public delegate void ChunkUnloadedEventHandler(string chunkId);

	private readonly Dictionary<string, Node3D> _loadedChunks = new();
	private readonly Dictionary<string, PackedScene> _cachedScenes = new();
	private readonly Dictionary<string, string> _loadingChunks = new();
	private readonly HashSet<string> _pendingMount = new();

	public override void _Ready()
	{
		AddToGroup("world_chunk_manager");
		SetProcess(false);

		ChunksContainer ??= GetParent() as Node3D;
		RegisterPreplacedInitialChunk();
	}

	public override void _Process(double delta)
	{
		if (_loadingChunks.Count == 0)
		{
			SetProcess(false);
			return;
		}

		var completedIds = new List<string>();
		foreach (var entry in _loadingChunks)
		{
			string chunkId = entry.Key;
			string path = entry.Value;
			var status = ResourceLoader.LoadThreadedGetStatus(path);
			if (status == ResourceLoader.ThreadLoadStatus.InProgress)
			{
				continue;
			}

			completedIds.Add(chunkId);
			if (status == ResourceLoader.ThreadLoadStatus.Loaded)
			{
				var scene = ResourceLoader.LoadThreadedGet(path) as PackedScene;
				if (scene is null)
				{
					GD.PushError($"WorldChunkManager: loaded resource is not a PackedScene for '{chunkId}' ({path}).");
					_pendingMount.Remove(chunkId);
					continue;
				}

				_cachedScenes[chunkId] = scene;
				Log($"Preloaded chunk '{chunkId}' from '{path}'.");
				if (_pendingMount.Remove(chunkId))
				{
					MountChunk(chunkId, scene);
				}
			}
			else
			{
				GD.PushError($"WorldChunkManager: failed to load chunk '{chunkId}' ({path}), status={status}.");
				_pendingMount.Remove(chunkId);
			}
		}

		foreach (string chunkId in completedIds)
		{
			_loadingChunks.Remove(chunkId);
		}

		if (_loadingChunks.Count == 0)
		{
			SetProcess(false);
		}
	}

	/// <summary>
	/// Starts background threaded loading for the specified chunk if it exists and is not already cached.
	/// </summary>
	public void PreloadChunk(string chunkId)
	{
		if (string.IsNullOrEmpty(chunkId) || _loadedChunks.ContainsKey(chunkId) ||
			_cachedScenes.ContainsKey(chunkId) || _loadingChunks.ContainsKey(chunkId))
		{
			return;
		}

		if (!TryGetValidChunkPath(chunkId, out string path))
		{
			return;
		}

		Error err = ResourceLoader.LoadThreadedRequest(path);
		if (err != Error.Ok)
		{
			GD.PushError($"WorldChunkManager: LoadThreadedRequest failed for '{chunkId}' ({path}): {err}.");
			return;
		}

		_loadingChunks[chunkId] = path;
		SetProcess(true);
		Log($"Started async preload for chunk '{chunkId}' ({path}).");
	}

	/// <summary>
	/// Mounts the chunk immediately if cached, or requests async loading and mounts upon completion.
	/// </summary>
	public void LoadChunk(string chunkId)
	{
		if (string.IsNullOrEmpty(chunkId) || _loadedChunks.ContainsKey(chunkId))
		{
			return;
		}

		if (_cachedScenes.TryGetValue(chunkId, out PackedScene cached))
		{
			MountChunk(chunkId, cached);
			return;
		}

		if (!TryGetValidChunkPath(chunkId, out _))
		{
			return;
		}

		_pendingMount.Add(chunkId);
		PreloadChunk(chunkId);
	}

	/// <summary>
	/// Unloads and frees a mounted chunk, cancelling any pending load or cached scene for it.
	/// </summary>
	public void UnloadChunk(string chunkId)
	{
		if (string.IsNullOrEmpty(chunkId))
		{
			return;
		}

		_pendingMount.Remove(chunkId);
		_cachedScenes.Remove(chunkId);
		_loadingChunks.Remove(chunkId);

		if (_loadedChunks.Remove(chunkId, out Node3D instance) && IsInstanceValid(instance))
		{
			instance.QueueFree();
			EmitSignal(SignalName.ChunkUnloaded, chunkId);
			Log($"Unloaded chunk '{chunkId}'.");
		}
	}

	public bool IsChunkLoaded(string chunkId)
	{
		return _loadedChunks.TryGetValue(chunkId, out Node3D instance) && IsInstanceValid(instance);
	}

	public Godot.Collections.Array<string> GetLoadedChunkIds()
	{
		var ids = new Godot.Collections.Array<string>();
		foreach (var entry in _loadedChunks)
		{
			if (IsInstanceValid(entry.Value))
			{
				ids.Add(entry.Key);
			}
		}

		return ids;
	}

	private Node3D RegisterPreplacedInitialChunk()
	{
		if (PreplacedInitialChunkPath is null || PreplacedInitialChunkPath.IsEmpty)
		{
			return null;
		}

		var initialChunk = GetNodeOrNull<Node3D>(PreplacedInitialChunkPath);
		if (initialChunk is null)
		{
			GD.PushWarning($"WorldChunkManager: PreplacedInitialChunkPath '{PreplacedInitialChunkPath}' was not found.");
			return null;
		}

		_loadedChunks[InitialChunkId] = initialChunk;
		Log($"Registered preplaced initial chunk '{InitialChunkId}' -> '{initialChunk.Name}'.");
		return initialChunk;
	}

	private bool TryGetValidChunkPath(string chunkId, out string path)
	{
		path = string.Empty;
		if (!ChunkPaths.TryGetValue(chunkId, out string configuredPath) || string.IsNullOrEmpty(configuredPath))
		{
			GD.PushWarning($"WorldChunkManager: no path configured for chunk '{chunkId}'.");
			return false;
		}

		if (!ResourceLoader.Exists(configuredPath))
		{
			Log($"Chunk '{chunkId}' skipped; scene does not exist yet at '{configuredPath}'.");
			return false;
		}

		path = configuredPath;
		return true;
	}

	private void MountChunk(string chunkId, PackedScene scene)
	{
		if (_loadedChunks.ContainsKey(chunkId) || ChunksContainer is null)
		{
			return;
		}

		var instance = scene.Instantiate<Node3D>();
		ChunksContainer.AddChild(instance);
		_loadedChunks[chunkId] = instance;
		EmitSignal(SignalName.ChunkLoaded, chunkId, instance);
		Log($"Mounted chunk '{chunkId}' under '{ChunksContainer.Name}'.");
	}

	private void Log(string message)
	{
		if (DebugLog)
		{
			GD.Print($"[WorldChunkManager] {message}");
		}
	}
}
