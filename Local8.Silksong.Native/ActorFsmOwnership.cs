using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;

namespace Local8.Silksong.Native;

internal static class ActorFsmOwnership
{
	private sealed class Binding
	{
		internal readonly LocalSession Session;

		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal readonly Fsm? Root;

		internal readonly bool Scene;

		internal readonly string Stamp;

		internal Binding(LocalSession session, PlayerSlot player, Fsm? root = null, bool scene = false)
		{
			Session = session;
			Player = player;
			Identity = new ActorPreparation(session, player);
			Root = root;
			Scene = scene;
			Stamp = "P" + (player.Index + 1) + " generation=" + player.Handle.Generation + " body=" + RuntimeHelpers.GetHashCode(player.Hero) + " data=" + RuntimeHelpers.GetHashCode(player.Data);
		}
	}

	private static readonly ConditionalWeakTable<Fsm, Binding> owners = new ConditionalWeakTable<Fsm, Binding>();

	private static readonly FieldAccess.InstanceField<Fsm, List<Fsm>?> Children = FieldAccess.Instance<Fsm, List<Fsm>>("subFsmList");

	internal static void Bind(LocalSession session, PlayerSlot player, Fsm? fsm)
	{
		Register(fsm, new Binding(session, player));
	}

	internal static void BindScene(LocalSession session, PlayerSlot player, Fsm fsm)
	{
		Register(fsm, new Binding(session, player, fsm, scene: true));
	}

	internal static string Describe(LocalSession session, Fsm? fsm)
	{
		if (fsm == null || !owners.TryGetValue(fsm, out Binding value))
		{
			return "binding=none";
		}
		return "binding=" + (value.Scene ? "scene" : "body") + " " + value.Stamp + " current=" + (session == value.Session && value.Identity.Current) + " root=" + Id(value.Root);
	}

	internal static string Id(Fsm? fsm)
	{
		if (fsm != null)
		{
			return fsm.Name + "#" + RuntimeHelpers.GetHashCode(fsm);
		}
		return "none";
	}

	internal static bool ReconcileReceiver(LocalSession session, Fsm fsm, PlayerSlot receiver, out string reason)
	{
		reason = "unbound";
		if (!owners.TryGetValue(fsm, out Binding value))
		{
			return true;
		}
		if (!value.Scene)
		{
			reason = "body-registration";
			return false;
		}
		if (session != value.Session || !value.Identity.Current)
		{
			reason = "retired-scene-registration";
			return false;
		}
		Fsm root = value.Root;
		bool flag = false;
		int num = 0;
		Fsm fsm2 = fsm;
		while (fsm2 != null && num++ < 64)
		{
			if (fsm2 == root)
			{
				flag = true;
				break;
			}
			if (fsm2.Host == fsm2)
			{
				break;
			}
			fsm2 = fsm2.Host;
		}
		if (!flag || root == null || !owners.TryGetValue(root, out Binding value2) || value2 != value)
		{
			reason = "independent-scene-root";
			return false;
		}
		if (value.Player == receiver)
		{
			reason = "scene-receiver-confirmed";
			return true;
		}
		Binding binding = new Binding(session, receiver, root, scene: true);
		HashSet<Fsm> seen = new HashSet<Fsm>(ReferenceComparer<Fsm>.Instance);
		ReconcileTree(root, value, binding, seen);
		num = 0;
		Fsm fsm3 = fsm;
		while (fsm3 != null && num++ < 64)
		{
			if (owners.TryGetValue(fsm3, out Binding value3) && value3 == value)
			{
				owners.Remove(fsm3);
				owners.Add(fsm3, binding);
			}
			if (fsm3 == root)
			{
				break;
			}
			fsm3 = fsm3.Host;
		}
		reason = "scene-receiver-reconciled";
		return true;
	}

	internal static void FromInteraction(LocalSession session, PlayerSlot player, Fsm fsm)
	{
		if (!session.Bound || !session.IsCurrent(player) || session.InteractionRouting.BoundFor(fsm) != player || !owners.TryGetValue(fsm, out Binding value) || !value.Scene || value.Session != session || (value.Player == player && value.Identity.Current))
		{
			return;
		}
		Fsm root = value.Root;
		bool flag = false;
		int num = 0;
		Fsm fsm2 = fsm;
		while (fsm2 != null && num++ < 64)
		{
			if (fsm2 == root)
			{
				flag = true;
				break;
			}
			fsm2 = fsm2.Host;
		}
		if (!flag || root == null || !owners.TryGetValue(root, out Binding value2) || value2 != value)
		{
			return;
		}
		Binding binding = new Binding(session, player, root, scene: true);
		HashSet<Fsm> seen = new HashSet<Fsm>(ReferenceComparer<Fsm>.Instance);
		ReconcileTree(root, value, binding, seen);
		num = 0;
		Fsm fsm3 = fsm;
		while (fsm3 != null && num++ < 64)
		{
			if (owners.TryGetValue(fsm3, out Binding value3) && value3 == value)
			{
				owners.Remove(fsm3);
				owners.Add(fsm3, binding);
			}
			if (fsm3 == root)
			{
				break;
			}
			fsm3 = fsm3.Host;
		}
		session.Trace?.Record("interaction-fsm", "scene claim root=" + Id(root) + " fsm=" + Id(fsm) + " old=" + value.Stamp + " next=" + binding.Stamp + " requestVersion=" + session.InteractionRouting.Version, player.Index + 1);
	}

	private static void ReconcileTree(Fsm fsm, Binding old, Binding next, HashSet<Fsm> seen)
	{
		if (!seen.Add(fsm) || !owners.TryGetValue(fsm, out Binding value) || value != old)
		{
			return;
		}
		owners.Remove(fsm);
		owners.Add(fsm, next);
		List<Fsm> list = Children.Get(fsm);
		if (list == null)
		{
			return;
		}
		foreach (Fsm item in list)
		{
			if (item != null && item.Host == fsm)
			{
				ReconcileTree(item, old, next, seen);
			}
		}
	}

	private static void Register(Fsm? fsm, Binding binding)
	{
		if (fsm != null)
		{
			owners.Remove(fsm);
			owners.Add(fsm, binding);
			List<Fsm> list = Children.Get(fsm);
			if (list != null && list.Count != 0)
			{
				HashSet<Fsm> seen = new HashSet<Fsm>(ReferenceComparer<Fsm>.Instance) { fsm };
				RegisterChildren(fsm, binding, seen);
			}
		}
	}

	private static void RegisterChildren(Fsm parent, Binding binding, HashSet<Fsm> seen)
	{
		List<Fsm> list = Children.Get(parent);
		if (list == null)
		{
			return;
		}
		foreach (Fsm item in list)
		{
			if (item != null && item.Host == parent && seen.Add(item))
			{
				if (!owners.TryGetValue(item, out Binding value))
				{
					value = binding;
					owners.Add(item, binding);
				}
				RegisterChildren(item, value, seen);
			}
		}
	}

	internal static void Inherit(LocalSession session, Fsm child, Fsm? host)
	{
		if (host != null && owners.TryGetValue(host, out Binding value) && value.Session == session)
		{
			owners.Remove(child);
			owners.Add(child, value);
		}
	}

	// True when fsm (or a host up its chain) carries a scene binding to `player`.
	internal static bool SceneOwnedBy(LocalSession session, Fsm? fsm, PlayerSlot player)
	{
		int num = 0;
		while (fsm != null && num++ < 64)
		{
			if (owners.TryGetValue(fsm, out Binding value))
			{
				if (value.Scene && value.Session == session && value.Player == player)
				{
					return value.Identity.Current;
				}
				return false;
			}
			fsm = fsm.Host;
		}
		return false;
	}

	internal static bool TryOwner(LocalSession session, Fsm? fsm, out PlayerSlot? player)
	{
		player = null;
		if (fsm == null || !owners.TryGetValue(fsm, out Binding value))
		{
			return false;
		}
		if (session == value.Session && value.Identity.Current)
		{
			player = value.Player;
		}
		return true;
	}
}
