using HutongGames.PlayMaker;

namespace Local8.Silksong.Native;

internal interface IWeakWalker
{
	Fsm Machine { get; }

	void Update();

	void FixedUpdate();

	void Stop(bool ownsMotion);
}
