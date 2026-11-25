using System;
using System.Threading;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NativeContext
{
	private struct Frame
	{
		internal PlayerSlot? Previous;

		internal bool Selection;

		internal HeroController Hero;

		internal HeroController GameHero;

		internal HeroController InputHero;

		internal PlayerData Data;

		internal PlayerData GameData;

		internal PlayerData InputData;

		internal int Serial;
	}

	internal readonly struct Lease : IDisposable
	{
		private readonly NativeContext? owner;

		private readonly int level;

		private readonly int id;

		internal Lease(NativeContext owner, int level, int id)
		{
			this.owner = owner;
			this.level = level;
			this.id = id;
		}

		public void Dispose()
		{
			owner?.Exit(level, id);
		}
	}

	private readonly LocalSession session;

	private readonly int thread = Thread.CurrentThread.ManagedThreadId;

	private readonly Frame[] frames = new Frame[64];

	private int depth;

	private int serial;

	private static readonly FieldAccess.StaticField<HeroController> Hero = FieldAccess.Static<HeroController>(typeof(HeroController), "_instance");

	private static readonly FieldAccess.InstanceField<GameManager, HeroController> GameHero = FieldAccess.Instance<GameManager, HeroController>("<hero_ctrl>k__BackingField");

	private static readonly FieldAccess.InstanceField<InputHandler, HeroController> InputHero = FieldAccess.Instance<InputHandler, HeroController>("heroCtrl");

	private static readonly FieldAccess.InstanceField<InputHandler, PlayerData> InputData = FieldAccess.Instance<InputHandler, PlayerData>("playerData");

	private static readonly FieldAccess.InstanceField<InputHandler, float[]> InputQueue = FieldAccess.Instance<InputHandler, float[]>("buttonQueueTimers");

	private static readonly FieldAccess.InstanceField<InputHandler, bool> Pause = FieldAccess.Instance<InputHandler, bool>("<PauseAllowed>k__BackingField");

	private static readonly FieldAccess.StaticField<int> Control = FieldAccess.Static<int>(typeof(HeroController), "<ControlVersion>k__BackingField");

	private static readonly FieldAccess.StaticField<UniqueList<ICancellable>> Cancellables = FieldAccess.Static<UniqueList<ICancellable>>(typeof(HeroUtility), "cancellables");

	private static readonly FieldAccess.StaticField<HeroChargeEffects?> Charge = FieldAccess.Static<HeroChargeEffects>(typeof(ManagerSingleton<HeroChargeEffects>), "<UnsafeInstance>k__BackingField");

	private static readonly FieldAccess.StaticField<HeroTalkAnimation?> Talk = FieldAccess.Static<HeroTalkAnimation>(typeof(HeroTalkAnimation), "_instance");

	private static readonly FieldAccess.StaticField<CollectableItemHeroReaction?> Reaction = FieldAccess.Static<CollectableItemHeroReaction>(typeof(CollectableItemHeroReaction), "_instance");

	private static readonly FieldAccess.StaticField<Vector2> ReactionOffset = FieldAccess.Static<Vector2>(typeof(CollectableItemHeroReaction), "<NextEffectOffset>k__BackingField");

	private static readonly FieldAccess.StaticField<RandomAudioClipTable?> TalkAudio = FieldAccess.Static<RandomAudioClipTable>(typeof(HeroTalkAnimation), "overrideTalkAudioTable");

	private static readonly FieldAccess.StaticField<int> TalkOverride = FieldAccess.Static<int>(typeof(HeroTalkAnimation), "talkOverrideID");

	private static readonly FieldAccess.InstanceField<GameManager, int> QueuedBlue = FieldAccess.Instance<GameManager, int>("queuedBlueHealth");

	internal PlayerSlot? Current { get; private set; }

	internal bool IsTargetSelection { get; private set; }

	internal NativeContext(LocalSession session)
	{
		this.session = session;
	}

	internal Lease Enter(PlayerSlot? slot, bool targetSelection = false)
	{
		if (slot == null)
		{
			return default;
		}
		if (Thread.CurrentThread.ManagedThreadId != thread)
		{
			throw new InvalidOperationException("Local8 actor context is main-thread only.");
		}
		if (!session.IsCurrent(slot))
		{
			return default;
		}
		if (Current == slot && IsTargetSelection == targetSelection)
		{
			return default;
		}
		if (depth >= frames.Length)
		{
			throw new InvalidOperationException("Local8 nested actor limit exceeded.");
		}
		Frame frame = new Frame
		{
			Previous = Current,
			Selection = IsTargetSelection,
			Hero = Hero.Get(),
			GameHero = GameHero.Get(session.Manager),
			InputHero = InputHero.Get(session.Input),
			Data = PlayerData.instance,
			GameData = session.Manager.playerData,
			InputData = InputData.Get(session.Input),
			Serial = ++serial
		};
		Capture(Current ?? session.Primary);
		if (Current != null && Current.Index != 0)
		{
			PlayerDataPartition.CopyWorld(Current.Data, session.Primary.Data);
		}
		if (slot.Index != 0)
		{
			PlayerDataPartition.CopyWorld(session.Primary.Data, slot.Data);
		}
		Hero.Set(slot.Hero);
		GameHero.Set(session.Manager, slot.Hero);
		InputHero.Set(session.Input, slot.Hero);
		PlayerData.instance = slot.Data;
		session.Manager.playerData = slot.Data;
		InputData.Set(session.Input, slot.Data);
		int level = depth;
		frames[depth++] = frame;
		Current = slot;
		IsTargetSelection = targetSelection;
		Lease result = new Lease(this, level, frame.Serial);
		try
		{
			Apply(slot);
			return result;
		}
		catch
		{
			result.Dispose();
			throw;
		}
	}

	private void Capture(PlayerSlot p)
	{
		InputHandler input = session.Input;
		p.NativeController = input.gameController;
		p.AcceptingInput = input.acceptingInput;
		p.ForceDreamRepress = input.ForceDreamNailRePress;
		p.PauseAllowed = Pause.Get(input);
		p.Actions = input.inputActions;
		p.Queue = InputQueue.Get(input);
		p.ControlVersion = Control.Get();
		p.BoxInactive = HeroBox.Inactive;
		p.Cancellables = Cancellables.Get();
		p.Tools.Capture(session.ToolManager);
		p.Talk = Talk.Get();
		p.Reaction = Reaction.Get();
		p.ReactionOffset = ReactionOffset.Get();
		p.TalkAudio = TalkAudio.Get();
		p.TalkOverride = TalkOverride.Get();
		p.QueuedBlueHealth = QueuedBlue.Get(session.Manager);
		session.Bounces?.Capture(p);
	}

	private void Apply(PlayerSlot p)
	{
		InputHandler input = session.Input;
		input.gameController = ((p.Index == 0) ? p.NativeController : p.Device);
		input.acceptingInput = p.AcceptingInput;
		input.ForceDreamNailRePress = p.ForceDreamRepress;
		Pause.Set(input, p.PauseAllowed);
		input.inputActions = p.Actions;
		InputQueue.Set(input, p.Queue);
		Control.Set(p.ControlVersion);
		HeroBox.Inactive = p.BoxInactive;
		Cancellables.Set(p.Cancellables);
		p.Tools.Apply(session.ToolManager);
		Charge.Set(p.Charge);
		Talk.Set(p.Talk);
		Reaction.Set(p.Reaction);
		ReactionOffset.Set(p.ReactionOffset);
		TalkAudio.Set(p.TalkAudio);
		TalkOverride.Set(p.TalkOverride);
		QueuedBlue.Set(session.Manager, p.QueuedBlueHealth);
		session.Bounces?.Apply(p);
		session.Performances?.Apply(p);
	}

	private void Exit(int level, int id)
	{
		if (level >= depth || frames[level].Serial != id)
		{
			return;
		}
		if (level != depth - 1)
		{
			throw new InvalidOperationException("Local8 scopes must close in reverse order.");
		}
		Frame frame = frames[--depth];
		try
		{
			if (Current != null)
			{
				Capture(Current);
				if (Current.Index != 0)
				{
					PlayerDataPartition.CopyWorld(Current.Data, session.Primary.Data);
				}
			}
			if (frame.Previous != null && frame.Previous.Index != 0)
			{
				PlayerDataPartition.CopyWorld(session.Primary.Data, frame.Previous.Data);
			}
		}
		finally
		{
			Hero.Set(frame.Hero);
			GameHero.Set(session.Manager, frame.GameHero);
			InputHero.Set(session.Input, frame.InputHero);
			PlayerData.instance = frame.Data;
			session.Manager.playerData = frame.GameData;
			InputData.Set(session.Input, frame.InputData);
			Current = frame.Previous;
			IsTargetSelection = frame.Selection;
			Apply(Current ?? session.Primary);
		}
	}

	internal string InputSnapshot()
	{
		return "context=" + ((Current == null) ? "outside" : ("P" + (Current.Index + 1))) + " depth=" + depth + " selection=" + IsTargetSelection + " hero=" + Owner(Hero.Get(), 0) + " managerHero=" + Owner(GameHero.Get(session.Manager), 0) + " inputHero=" + Owner(InputHero.Get(session.Input), 0) + " actions=" + Owner(session.Input.inputActions, 2) + " data=" + Owner(PlayerData.instance, 1) + " managerData=" + Owner(session.Manager.playerData, 1) + " inputData=" + Owner(InputData.Get(session.Input), 1);
		string Owner(object? value, int kind)
		{
			if (value == null)
			{
				return "null";
			}
			PlayerSlot[] slots = session.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (value == kind switch
				{
					1 => (object)playerSlot.Data, 
					0 => playerSlot.Hero, 
					_ => playerSlot.Actions, 
				})
				{
					return "P" + (playerSlot.Index + 1);
				}
			}
			return "unregistered";
		}
	}

	internal void RefreshPrimaryInput()
	{
		if (depth == 0)
		{
			Capture(session.Primary);
		}
	}

	internal void AssertOutside()
	{
		if (depth != 0)
		{
			throw new InvalidOperationException("Actor context escaped a callback.");
		}
	}
}
