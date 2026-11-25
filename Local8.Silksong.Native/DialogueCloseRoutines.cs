using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class DialogueCloseRoutines
{
	private sealed class Close : IEnumerator, IDisposable
	{
		internal readonly DialogueCloseRoutines manager;

		internal readonly DialogueBox box;

		internal readonly PlayerSlot player;

		private readonly NPCControlBase npc;

		private readonly object token;

		private readonly ActorPreparation identity;

		private readonly IEnumerator native;

		private readonly Action? callback;

		internal OwnedRoutine? Routine;

		private bool disposed;

		private bool finished;

		private bool finishing;

		private bool yielded;

		private bool inStep;

		private bool callbackDelivered;

		internal bool InStep => inStep;

		private bool SessionCurrent => LocalSession.Active == manager.s;

		internal bool Admitted
		{
			get
			{
				if (!disposed && SessionCurrent && identity.Current && manager.s.InteractionRouting.ClosingCurrent(token) && manager.active.TryGetValue(box, out Close value) && value == this && manager.alive(box))
				{
					return (object)Box.Get() == box;
				}
				return false;
			}
		}

		private bool MayAdvance
		{
			get
			{
				if (Admitted)
				{
					return (object)Instigator.Get(box) == npc;
				}
				return false;
			}
		}

		public object? Current => native.Current;

		internal Close(DialogueCloseRoutines manager, DialogueBox box, NPCControlBase npc, PlayerSlot player, object token, IEnumerator native)
		{
			this.manager = manager;
			this.box = box;
			this.npc = npc;
			this.player = player;
			this.token = token;
			this.native = native;
			identity = new ActorPreparation(manager.s, player);
			callback = (Action)NativeCallback.GetValue(native);
			NativeCallback.SetValue(native, new Action(Hidden));
		}

		private void Hidden()
		{
			if (inStep && Admitted && (object)Instigator.Get(box) == null && manager.alive(npc) && !callbackDelivered)
			{
				callbackDelivered = true;
				callback?.Invoke();
			}
		}

		private bool Advance()
		{
			Close executing = DialogueCloseRoutines.executing;
			DialogueCloseRoutines.executing = this;
			inStep = true;
			try
			{
				using (manager.s.Context.Enter(player))
				{
					bool flag = manager.step(native);
					yielded |= flag;
					if (!flag)
					{
						finished = true;
					}
					return flag;
				}
			}
			catch
			{
				finished = true;
				throw;
			}
			finally
			{
				inStep = false;
				DialogueCloseRoutines.executing = executing;
			}
		}

		public bool MoveNext()
		{
			if (disposed || finished)
			{
				return false;
			}
			if (!MayAdvance)
			{
				finished = true;
				return false;
			}
			return Advance();
		}

		public void Reset()
		{
			throw new NotSupportedException();
		}

		public void Dispose()
		{
			if (disposed || finishing)
			{
				return;
			}
			finishing = true;
			try
			{
				bool flag = false;
				int num = 0;
				while (!finished && MayAdvance && num < 2)
				{
					if (yielded && !flag)
					{
						flag = true;
						using (manager.s.Context.Enter(player))
						{
							manager.hide(box);
							if (!MayAdvance)
							{
								break;
							}
						}
					}
					Advance();
					num++;
				}
				if (!finished && MayAdvance)
				{
					throw new InvalidOperationException("El cierre nativo de diálogo cambió su contrato de finalización.");
				}
			}
			finally
			{
				disposed = true;
				if (manager.active.TryGetValue(box, out Close value) && value == this)
				{
					manager.active.Remove(box);
				}
				(native as IDisposable)?.Dispose();
			}
		}
	}

	private static readonly Type NativeType;

	private static readonly FieldInfo NativeHost;

	private static readonly FieldInfo NativeCallback;

	private static readonly FieldAccess.InstanceField<DialogueBox, NPCControlBase?> Instigator;

	private static readonly FieldAccess.StaticField<DialogueBox?> Box;

	[ThreadStatic]
	private static Close? executing;

	private readonly LocalSession s;

	private readonly Func<UnityEngine.Object, bool> alive;

	private readonly Func<IEnumerator, bool> step;

	private readonly Action<DialogueBox> hide;

	private int clearing;

	private readonly Dictionary<DialogueBox, Close> active = new Dictionary<DialogueBox, Close>(ReferenceComparer<DialogueBox>.Instance);

	static DialogueCloseRoutines()
	{
		NativeType = typeof(DialogueBox).GetNestedTypes(BindingFlags.NonPublic).Single((Type t) => t.Name.StartsWith("<CloseAndEnd>", StringComparison.Ordinal));
		NativeHost = FieldAccess.Field(NativeType, "<>4__this");
		NativeCallback = FieldAccess.Field(NativeType, "onBoxHidden");
		Instigator = FieldAccess.Instance<DialogueBox, NPCControlBase>("instigator");
		Box = FieldAccess.Static<DialogueBox>(typeof(DialogueBox), "_instance");
		if (typeof(DialogueBox).Module.ModuleVersionId != new Guid("d16b7df8-836a-4f56-9471-1c32983a4eee") || NativeHost.FieldType != typeof(DialogueBox) || NativeCallback.FieldType != typeof(Action))
		{
			throw new NotSupportedException("El cierre nativo de diálogo necesita revisar su contrato antes de usar este ensamblado del juego.");
		}
	}

	internal DialogueCloseRoutines(LocalSession s, Func<UnityEngine.Object, bool>? alive = null, Func<IEnumerator, bool>? step = null, Action<DialogueBox>? hide = null)
	{
		this.s = s;
		this.alive = alive ?? ((Func<UnityEngine.Object, bool>)((UnityEngine.Object box) => box));
		this.step = step ?? ((Func<IEnumerator, bool>)((IEnumerator inner) => inner.MoveNext()));
		this.hide = hide ?? ((Action<DialogueBox>)((DialogueBox _) =>
		{
			DialogueBox.HideInstant();
		}));
	}

	internal IEnumerator Wrap(DialogueBox box, IEnumerator native)
	{
		if (clearing > 0 || native.GetType() != NativeType || NativeHost.GetValue(native) != box)
		{
			return native;
		}
		NPCControlBase nPCControlBase = Instigator.Get(box);
		PlayerSlot playerSlot = s.InteractionRouting.ClosingOwner(box, nPCControlBase, out object token);
		if (playerSlot == null || token == null)
		{
			if (s.InteractionRouting.HasBinding(box) || ((object)nPCControlBase != null && s.InteractionRouting.HasBinding(nPCControlBase)))
			{
				(native as IDisposable)?.Dispose();
				return PartyDeath.Empty();
			}
			return native;
		}
		Close close = new Close(this, box, nPCControlBase, playerSlot, token, native);
		active.TryGetValue(box, out Close value);
		active[box] = close;
		try
		{
			value?.Routine?.Dispose();
			close.Routine = new OwnedRoutine(s, playerSlot, close, menu: false, terminal: true);
			return close.Routine;
		}
		catch
		{
			close.Dispose();
			throw;
		}
	}

	internal IEnumerator Child(DialogueBox box, IEnumerator native)
	{
		Close close = executing;
		if (close == null || close.manager != this || (object)close.box != box || !close.Admitted)
		{
			return native;
		}
		return new OwnedRoutine(s, close.player, native, menu: false, terminal: true);
	}

	private void Stop(Close close)
	{
		try
		{
			close.Routine?.Dispose();
		}
		finally
		{
			if (!close.InStep && active.TryGetValue(close.box, out Close value) && value == close)
			{
				active.Remove(close.box);
			}
		}
	}

	internal void Retire(PlayerSlot p)
	{
		List<Exception> list = new List<Exception>();
		Close[] array = active.Values.ToArray();
		foreach (Close close in array)
		{
			if (close.player == p)
			{
				try
				{
					Stop(close);
				}
				catch (Exception item)
				{
					list.Add(item);
				}
			}
		}
		if (list.Count > 0)
		{
			throw new AggregateException("Dialogue retirement cleanup failed.", list);
		}
	}

	internal void Clear()
	{
		clearing++;
		try
		{
			List<Exception> list = new List<Exception>();
			Close[] array = active.Values.ToArray();
			foreach (Close close in array)
			{
				try
				{
					Stop(close);
				}
				catch (Exception item)
				{
					list.Add(item);
				}
			}
			if (list.Count > 0)
			{
				throw new AggregateException("Dialogue close cleanup failed.", list);
			}
		}
		finally
		{
			clearing--;
		}
	}
}
