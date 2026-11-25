using UnityEngine;

namespace Local8.Silksong.Native;

internal abstract class ParticleScaleBackend
{
	internal abstract bool Alive(Object? value);

	internal abstract GameObject? Parent(SetParticleScale effect);

	internal abstract Rigidbody2D? Body(SetParticleScale effect);
}
