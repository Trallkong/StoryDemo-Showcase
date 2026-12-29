using Godot;

public enum OceanSeaState
{
	Calm = 0,
	Moderate = 1,
	Rough = 2,
	Storm = 3
}

public readonly struct GerstnerWave
{
	public Vector2 Direction { get; }
	public float Wavelength { get; }
	public float Amplitude { get; }

	public GerstnerWave(float dirX, float dirZ, float wavelength, float amplitude)
	{
		Direction = new Vector2(dirX, dirZ).Normalized();
		Wavelength = wavelength;
		Amplitude = amplitude;
	}

	public Vector4 ToShaderVec4()
	{
		return new Vector4(Direction.X, Direction.Y, Wavelength, Amplitude);
	}
}

public readonly struct SeaStatePreset
{
	public string DisplayName { get; }
	public float WaveScale { get; }
	public float Choppiness { get; }
	public float NormalStrength { get; }
	public float FoamAmount { get; }
	public float WindSpeed { get; }
	public float AudioVolumeDb { get; }

	public SeaStatePreset(
		string displayName,
		float waveScale,
		float choppiness,
		float normalStrength,
		float foamAmount,
		float windSpeed,
		float audioVolumeDb)
	{
		DisplayName = displayName;
		WaveScale = waveScale;
		Choppiness = choppiness;
		NormalStrength = normalStrength;
		FoamAmount = foamAmount;
		WindSpeed = windSpeed;
		AudioVolumeDb = audioVolumeDb;
	}
}

public static class OceanWaveParams
{
	public const float Gravity = 9.81f;
	public const int WaveCount = 8;

	// +Z direction pushes waves naturally from open sea (-Z) toward the cove beach and pier (+Z).
	public static readonly GerstnerWave[] BaseWaves =
	[
		new GerstnerWave(0.18f, 0.984f, 56.0f, 0.42f),
		new GerstnerWave(-0.32f, 0.947f, 37.0f, 0.30f),
		new GerstnerWave(0.44f, 0.898f, 22.5f, 0.22f),
		new GerstnerWave(-0.52f, 0.854f, 15.8f, 0.16f),
		new GerstnerWave(0.10f, 0.995f, 11.4f, 0.12f),
		new GerstnerWave(-0.26f, 0.966f, 8.1f, 0.085f),
		new GerstnerWave(0.62f, 0.785f, 5.9f, 0.062f),
		new GerstnerWave(-0.66f, 0.751f, 4.3f, 0.044f)
	];

	public static SeaStatePreset GetPreset(OceanSeaState state)
	{
		return state switch
		{
			OceanSeaState.Calm => new SeaStatePreset("平静海面", 0.42f, 0.55f, 0.45f, 0.25f, 2.0f, -16.0f),
			OceanSeaState.Moderate => new SeaStatePreset("真实海浪", 1.0f, 1.0f, 0.82f, 0.72f, 5.5f, -10.5f),
			OceanSeaState.Rough => new SeaStatePreset("大浪涌动", 1.55f, 1.18f, 1.05f, 1.15f, 11.0f, -6.5f),
			OceanSeaState.Storm => new SeaStatePreset("狂风暴浪", 2.10f, 1.28f, 1.25f, 1.55f, 18.0f, -3.0f),
			_ => new SeaStatePreset("真实海浪", 1.0f, 1.0f, 0.82f, 0.72f, 5.5f, -10.5f)
		};
	}

	public static Vector3 EvaluateDisplacement(Vector2 baseXZ, float time, float waveScale, float choppiness)
	{
		Vector3 disp = Vector3.Zero;

		for (int i = 0; i < BaseWaves.Length; i++)
		{
			GerstnerWave w = BaseWaves[i];
			float k = Mathf.Tau / w.Wavelength;
			float omega = Mathf.Sqrt(Gravity * k);
			float a = w.Amplitude * waveScale;
			float qA = Mathf.Min(a * choppiness, 0.78f / (WaveCount * k));
			float phase = (w.Direction.X * baseXZ.X + w.Direction.Y * baseXZ.Y) * k - omega * time;
			float s = Mathf.Sin(phase);
			float co = Mathf.Cos(phase);

			disp.X += w.Direction.X * qA * co;
			disp.Y += a * s;
			disp.Z += w.Direction.Y * qA * co;
		}

		return disp;
	}

	public static (float Height, Vector3 Normal, float Jacobian) SampleWaterHeightAndNormal(
		Vector2 worldXZ,
		float time,
		float waveScale,
		float choppiness)
	{
		// Two fixed-point inversion steps account for horizontal Gerstner displacement.
		Vector2 baseXZ = worldXZ;
		for (int iter = 0; iter < 2; iter++)
		{
			Vector3 d = EvaluateDisplacement(baseXZ, time, waveScale, choppiness);
			baseXZ = worldXZ - new Vector2(d.X, d.Z);
		}

		float height = 0.0f;
		Vector3 tangent = new Vector3(1.0f, 0.0f, 0.0f);
		Vector3 binormal = new Vector3(0.0f, 0.0f, 1.0f);

		for (int i = 0; i < BaseWaves.Length; i++)
		{
			GerstnerWave w = BaseWaves[i];
			float k = Mathf.Tau / w.Wavelength;
			float omega = Mathf.Sqrt(Gravity * k);
			float a = w.Amplitude * waveScale;
			float qA = Mathf.Min(a * choppiness, 0.78f / (WaveCount * k));
			float phase = (w.Direction.X * baseXZ.X + w.Direction.Y * baseXZ.Y) * k - omega * time;
			float s = Mathf.Sin(phase);
			float co = Mathf.Cos(phase);

			float qk = qA * k;
			float ak = a * k;

			height += a * s;

			tangent.X += -w.Direction.X * w.Direction.X * qk * s;
			tangent.Y += w.Direction.X * ak * co;
			tangent.Z += -w.Direction.X * w.Direction.Y * qk * s;

			binormal.X += -w.Direction.X * w.Direction.Y * qk * s;
			binormal.Y += w.Direction.Y * ak * co;
			binormal.Z += -w.Direction.Y * w.Direction.Y * qk * s;
		}

		Vector3 normal = binormal.Cross(tangent).Normalized();
		if (normal.Y < 0.0f)
		{
			normal = -normal;
		}

		float jacobian = tangent.X * binormal.Z - tangent.Z * binormal.X;
		return (height, normal, jacobian);
	}
}
