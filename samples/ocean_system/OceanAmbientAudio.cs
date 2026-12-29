using System;
using Godot;

public partial class OceanAmbientAudio : Node
{
	[Export] public float InitialVolumeDb = -10.5f;
	[Export] public float FadeSpeed = 2.0f;

	private AudioStreamPlayer _player;
	private float _currentVolumeDb;
	private float _targetVolumeDb;

	public override void _Ready()
	{
		_currentVolumeDb = InitialVolumeDb;
		_targetVolumeDb = InitialVolumeDb;

		_player = new AudioStreamPlayer
		{
			Name = "SurfLoopPlayer",
			Stream = SynthesizeSeamlessSurfLoop(),
			VolumeDb = _currentVolumeDb,
			Autoplay = true
		};

		int sfxIdx = AudioServer.GetBusIndex("SFX");
		_player.Bus = sfxIdx >= 0 ? "SFX" : "Master";

		AddChild(_player);
		_player.Play();
	}

	public override void _Process(double delta)
	{
		if (_player == null)
		{
			return;
		}

		float alpha = 1.0f - Mathf.Exp(-FadeSpeed * (float)delta);
		_currentVolumeDb = Mathf.Lerp(_currentVolumeDb, _targetVolumeDb, alpha);
		_player.VolumeDb = _currentVolumeDb;
	}

	public void SetTargetVolumeDb(float db)
	{
		_targetVolumeDb = db;
	}

	private static AudioStreamWav SynthesizeSeamlessSurfLoop()
	{
		const int sampleRate = 44100;
		const float durationSec = 16.0f;
		int frames = (int)(sampleRate * durationSec);

		// Generate raw stereo pink noise with an overlapping crossfade buffer for exact loop seamlessness.
		int crossfadeFrames = sampleRate * 2;
		int totalFrames = frames + crossfadeFrames;

		float[] rawL = new float[totalFrames];
		float[] rawR = new float[totalFrames];

		var rng = new Random(1337);
		GenerateFilteredOceanNoise(rawL, rng, 0.0f);
		GenerateFilteredOceanNoise(rawR, rng, 1.37f);

		// Apply periodic surf-wave swells (2 and 3 exact cycles in 16 seconds -> zero phase jump).
		float[] outL = new float[frames];
		float[] outR = new float[frames];

		for (int i = 0; i < frames; i++)
		{
			float sL = rawL[i];
			float sR = rawR[i];

			if (i < crossfadeFrames)
			{
				float t = (float)i / crossfadeFrames;
				float wA = Mathf.Sin(t * Mathf.Pi * 0.5f);
				float wB = Mathf.Cos(t * Mathf.Pi * 0.5f);
				sL = sL * wA + rawL[frames + i] * wB;
				sR = sR * wA + rawR[frames + i] * wB;
			}

			float phase = (float)i / frames;
			float envL = 0.54f
				+ 0.28f * Mathf.Sin(phase * Mathf.Tau * 2.0f)
				+ 0.16f * Mathf.Sin(phase * Mathf.Tau * 3.0f + 0.9f);
			float envR = 0.54f
				+ 0.28f * Mathf.Sin(phase * Mathf.Tau * 2.0f + 0.42f)
				+ 0.16f * Mathf.Sin(phase * Mathf.Tau * 3.0f + 1.45f);

			outL[i] = Mathf.Clamp(sL * envL, -0.95f, 0.95f);
			outR[i] = Mathf.Clamp(sR * envR, -0.95f, 0.95f);
		}

		// Interleaved 16-bit PCM stereo bytes.
		byte[] pcm = new byte[frames * 4];
		int bi = 0;
		for (int i = 0; i < frames; i++)
		{
			short vL = (short)(outL[i] * 32767.0f);
			short vR = (short)(outR[i] * 32767.0f);
			pcm[bi++] = (byte)(vL & 0xFF);
			pcm[bi++] = (byte)((vL >> 8) & 0xFF);
			pcm[bi++] = (byte)(vR & 0xFF);
			pcm[bi++] = (byte)((vR >> 8) & 0xFF);
		}

		return new AudioStreamWav
		{
			Format = AudioStreamWav.FormatEnum.Format16Bits,
			MixRate = sampleRate,
			Stereo = true,
			LoopMode = AudioStreamWav.LoopModeEnum.Forward,
			LoopBegin = 0,
			LoopEnd = frames,
			Data = pcm
		};
	}

	private static void GenerateFilteredOceanNoise(float[] buffer, Random rng, float seedOffset)
	{
		// Paul Kellet refined pink noise filter + dual low-pass bands (surf wash + deep ocean rumble).
		double b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0;
		double lpSurf = 0;
		double lpRumble = 0;
		double lpSurfCut = 0.055 + 0.004 * Math.Sin(seedOffset);
		double lpRumbleCut = 0.0085;

		for (int i = 0; i < buffer.Length; i++)
		{
			double white = rng.NextDouble() * 2.0 - 1.0;

			b0 = 0.99886 * b0 + white * 0.0555179;
			b1 = 0.99332 * b1 + white * 0.0750759;
			b2 = 0.96900 * b2 + white * 0.1538520;
			b3 = 0.86650 * b3 + white * 0.3104856;
			b4 = 0.55000 * b4 + white * 0.5329522;
			b5 = -0.7616 * b5 - white * 0.0168980;
			double pink = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362) * 0.11;
			b6 = white * 0.115926;

			lpSurf += lpSurfCut * (pink - lpSurf);
			lpRumble += lpRumbleCut * (pink - lpRumble);

			buffer[i] = (float)(lpSurf * 1.65 + lpRumble * 2.45);
		}
	}
}
