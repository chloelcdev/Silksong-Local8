using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyFleaGames
{
	internal enum Game
	{
		Unknown,
		Juggle,
		Dodge,
		Bounce
	}

	private sealed class Member
	{
		internal readonly PlayerSlot Player;

		internal readonly ActorPreparation Identity;

		internal bool Placed;

		internal bool Eliminated;

		internal bool Locked;

		internal bool GroundedAtLaunch;

		internal bool PositionHeld;

		internal Vector3 Point;

		internal Vector3 Standing;

		internal Vector3 Seated;

		internal RigidbodyConstraints2D PreviousConstraints;

		internal RigidbodyConstraints2D SeatConstraints;

		internal float Platform;

		internal double PlacedAtStep;

		internal FleaDodgeLanding Landing;

		internal FleaBounceLanding BounceLanding;

		internal int? Animation;

		internal int? OwnedControl;

		internal Member(LocalSession session, PlayerSlot p)
		{
			Player = p;
			Identity = new ActorPreparation(session, p);
		}
	}

	private sealed class Round
	{
		internal readonly Fsm Master;

		internal readonly Dictionary<int, Member> Members = new Dictionary<int, Member>();

		internal readonly Dictionary<Fsm, Member> Contacts = new Dictionary<Fsm, Member>();

		internal Game Kind;

		internal Member? Driver;

		internal Vector3 AuthoredPoint;

		internal double AdmittedAt;

		internal double DeferredAt;

		internal float FadeTime;

		internal float ResultWait;

		internal float StalledTime;

		internal bool Admitted;

		internal bool Released;

		internal bool Ending;

		internal bool Fading;

		internal bool Idle;

		internal bool Played;

		internal bool StartRetried;

		internal bool PlayRetried;

		internal Member? PlacedByGame;

		internal FsmState? DeferredStart;

		internal FsmState? NativeResult;

		internal FsmState? SuppressedResult;

		internal FsmState? ResultGate;

		internal Round(Fsm master, Game kind)
		{
			Master = master;
			Kind = kind;
		}
	}

	private const string Master = "flea_game_master_control";

	private const string Start = "Transition To Game";

	private const string ResultEntry = "Take Control";

	private static readonly Func<HeroController, bool, bool> TouchingGround = FieldAccess.OpenMethod<Func<HeroController, bool, bool>>(typeof(HeroController), "CheckTouchingGround", new Type[1] { typeof(bool) });

	private static readonly Action<HeroController, bool> Land = FieldAccess.OpenMethod<Action<HeroController, bool>>(typeof(HeroController), "BackOnGround", new Type[1] { typeof(bool) });

	private static readonly Action<HeroController, bool> ResetMotion = FieldAccess.OpenMethod<Action<HeroController, bool>>(typeof(HeroController), "ResetMotion", new Type[1] { typeof(bool) });

	private static readonly WeakRecoveryBackend RecoveryControls = new WeakRecoveryBackend();

	private readonly LocalSession s;

	private Round? round;

	private (Fsm Master, Vector3 Point)? bouncePad;

	internal bool Active => round != null;

	internal PartyFleaGames(LocalSession session)
	{
		s = session;
	}

	internal bool Eliminated(PlayerSlot p)
	{
		Round? round = this.round;
		if (round != null && round.Members.TryGetValue(p.Index, out Member value) && value.Identity.Current)
		{
			return value.Locked;
		}
		return false;
	}

	internal bool Preparing(PlayerSlot p)
	{
		Round round = this.round;
		if (round != null && !round.Released && !round.Ending && round.Members.TryGetValue(p.Index, out Member value))
		{
			return Available(value);
		}
		return false;
	}

	internal static bool IsMaster(string? name)
	{
		return string.Equals(name, "flea_game_master_control", StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsMasterResult(string? state)
	{
		bool flag;
		switch (state)
		{
		case "Show Results":
		case "Take Control":
		case "Dialogue":
		case "Game End":
		case "Inactive":
		case "Game Complete":
		case "Game Finished":
		case "Finish Game":
		case "Game Result":
		case "Take Hero Control":
		case "End":
		case "Results":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag && (state == null || !state.StartsWith("End ", StringComparison.Ordinal)))
		{
			return state?.StartsWith("Game Over", StringComparison.Ordinal) ?? false;
		}
		return true;
	}

	internal static bool SurvivorGame(Game game)
	{
		if ((uint)(game - 2) <= 1u)
		{
			return true;
		}
		return false;
	}

	internal static bool IsPlayingState(string? state)
	{
		if (state == "Playing" || state == "Increment Score")
		{
			return true;
		}
		return false;
	}

	internal static bool IsRoundResult(bool master, string? machine, string? state)
	{
		if (master)
		{
			return IsMasterResult(state);
		}
		bool flag = machine == "Dialogue";
		if (flag)
		{
			bool flag2;
			switch (state)
			{
			case "Take Control":
			case "Take Hero Control":
			case "End On Ground":
			case "End Land":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		return flag;
	}

	internal static bool HoldsRoundResult(Game game, bool ending, bool released, int survivors, bool master, string? machine, string? state)
	{
		if (SurvivorGame(game) && !ending && (!released || survivors > 0))
		{
			return IsRoundResult(master, machine, state);
		}
		return false;
	}

	internal static bool MayRestoreGround(double sincePlacement, float distance, float verticalSpeed)
	{
		if (sincePlacement >= 0.0 && sincePlacement <= 0.12 && distance <= 0.3f)
		{
			return Mathf.Abs(verticalSpeed) < 0.45f;
		}
		return false;
	}

	internal static bool AllowsBounceWater(bool admitted, double sincePlacement)
	{
		if (admitted)
		{
			return sincePlacement >= 0.65;
		}
		return false;
	}

	internal static Game Identify(string? value)
	{
		if (string.IsNullOrEmpty(value) || !value.Contains("flea", StringComparison.OrdinalIgnoreCase))
		{
			return Game.Unknown;
		}
		if (value.Contains("dodge", StringComparison.OrdinalIgnoreCase) || value.Contains("dodging", StringComparison.OrdinalIgnoreCase))
		{
			return Game.Dodge;
		}
		if (value.Contains("juggl", StringComparison.OrdinalIgnoreCase))
		{
			return Game.Juggle;
		}
		if (value.Contains("bounc", StringComparison.OrdinalIgnoreCase))
		{
			return Game.Bounce;
		}
		return Game.Unknown;
	}

	private static Game Identify(Fsm fsm)
	{
		Game game = Identify(fsm.GameObjectName);
		if (game != Game.Unknown)
		{
			return game;
		}
		Transform transform = (fsm.Owner ? fsm.Owner.transform : null);
		int num = 0;
		while ((bool)transform && num < 4)
		{
			game = Identify(transform.name);
			if (game != Game.Unknown)
			{
				return game;
			}
			num++;
			transform = transform.parent;
		}
		return Game.Unknown;
	}

	private static bool Belongs(Fsm fsm, Round current)
	{
		for (Fsm fsm2 = fsm; fsm2 != null; fsm2 = fsm2.Host)
		{
			if (fsm2 == current.Master)
			{
				return true;
			}
		}
		return false;
	}

	private static bool Available(Member member)
	{
		if (member.Identity.Current && member.Player.Requested && member.Player.Alive && member.Player.Connected)
		{
			return !member.Player.Suspended;
		}
		return false;
	}

	private static bool Survives(Member member)
	{
		if (member.Placed && Available(member))
		{
			return !member.Eliminated;
		}
		return false;
	}

	internal PlayerSlot? ScopeOwner(Fsm fsm)
	{
		Round round = this.round;
		if (round == null)
		{
			return null;
		}
		if (round.Contacts.TryGetValue(fsm, out Member value))
		{
			if (!value.Identity.Current)
			{
				return null;
			}
			return value.Player;
		}
		if (fsm.Name == "Fake Surface Water" && round.Kind == Game.Bounce)
		{
			Member? driver = round.Driver;
			if (driver != null && driver.Identity.Current)
			{
				return round.Driver.Player;
			}
		}
		if (Belongs(fsm, round))
		{
			Member driver2 = round.Driver;
			if (driver2 != null && driver2.Identity.Current)
			{
				return driver2.Player;
			}
		}
		return null;
	}

	internal bool RegisterContact(Fsm fsm, PlayerSlot? p)
	{
		Round round = this.round;
		if (round == null)
		{
			return true;
		}
		bool flag = fsm.Name == "Fake Surface Water" && round.Kind == Game.Bounce;
		if (flag && !AllowsBounceWater(round.Admitted, Time.timeAsDouble - round.AdmittedAt))
		{
			return false;
		}
		if (fsm.Name == "Bonk Hero" && round.Kind == Game.Dodge && !round.Released)
		{
			return false;
		}
		if (flag && round.Ending)
		{
			return false;
		}
		if (!flag && (round.Kind != Game.Dodge || !round.Admitted || fsm.Name != "Bonk Hero"))
		{
			return true;
		}
		if (p == null || !round.Members.TryGetValue(p.Index, out Member value) || value.Player != p || !Survives(value))
		{
			return false;
		}
		if (flag && !value.BounceLanding.EnteredCourse)
		{
			return false;
		}
		round.Contacts[fsm] = value;
		return true;
	}

	internal void ObservePlacement(Fsm fsm, Transform target)
	{
		Round round = this.round;
		if (round != null && Belongs(fsm, round) && !(round.Master.ActiveStateName != "Transition To Game") && !round.Admitted)
		{
			PlayerSlot playerSlot = s.Resolve(target);
			if (playerSlot != null && (object)playerSlot.Hero.transform == target && round.Members.TryGetValue(playerSlot.Index, out Member value))
			{
				round.AuthoredPoint = target.position;
				round.PlacedByGame = value;
			}
		}
	}

	internal GameObject? Target(Fsm fsm, GameObject? original)
	{
		PlayerSlot playerSlot = ScopeOwner(fsm);
		if (playerSlot == null || !original || (object)original == playerSlot.Hero.gameObject)
		{
			return original;
		}
		PlayerSlot playerSlot2 = s.Resolve(original);
		if (playerSlot2 == null || (object)original != playerSlot2.Hero.gameObject)
		{
			return original;
		}
		return playerSlot.Hero.gameObject;
	}

	internal bool BeforeState(Fsm fsm, FsmState next)
	{
		if (IsMaster(fsm.Name) && next.Name == "Transition To Game")
		{
			if (s.Count < 2)
			{
				return true;
			}
			Clear();
			Round round = new Round(fsm, Identify(fsm));
			PlayerSlot[] slots = s.Slots;
			foreach (PlayerSlot playerSlot in slots)
			{
				if (s.IsCurrent(playerSlot) && playerSlot.Requested && playerSlot.Alive && playerSlot.Connected && !playerSlot.Suspended)
				{
					round.Members.Add(playerSlot.Index, new Member(s, playerSlot));
				}
			}
			if (round.Members.Count >= 2)
			{
				this.round = round;
				s.ReportFlow("flea", "round start; " + round.Kind);
			}
			return true;
		}
		Round round2 = this.round;
		if (round2 == null)
		{
			return true;
		}
		bool flag = next.Name == "Idle";
		if (flag)
		{
			string name = fsm.Name;
			bool flag2 = ((name == "Bonk Hero" || name == "Fake Surface Water") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			round2.Contacts.Remove(fsm);
		}
		if (fsm.Name == "Fake Surface Water" && round2.Kind == Game.Bounce && next.Name == "Splash In" && !AllowsBounceWater(round2.Admitted, Time.timeAsDouble - round2.AdmittedAt))
		{
			return false;
		}
		if (round2.Admitted && round2.Kind == Game.Unknown && fsm.Name == "Bonk Hero" && next.Name == "Bonk")
		{
			round2.Kind = Game.Dodge;
			s.ReportFlow("flea", "dodge detected from its bonk controller");
		}
		if (!Belongs(fsm, round2))
		{
			return true;
		}
		bool flag3 = fsm == round2.Master;
		bool flag4 = IsRoundResult(flag3, fsm.Name, next.Name);
		if (flag3 && fsm.ActiveStateName == "Transition To Game" && !flag4 && !round2.Released)
		{
			if (!round2.Admitted)
			{
				Member placedByGame = round2.PlacedByGame;
				if (placedByGame != null && Available(placedByGame))
				{
					Admit(round2, placedByGame, round2.AuthoredPoint);
				}
			}
			if (round2.Admitted)
			{
				ReleasePlayers(round2);
			}
			if (!round2.Released)
			{
				if (round2.DeferredStart == null)
				{
					round2.DeferredStart = next;
					round2.DeferredAt = Time.timeAsDouble;
				}
				return false;
			}
			round2.DeferredStart = null;
		}
		if ((round2.Admitted & flag4) && SurvivorGame(round2.Kind) && !round2.Ending)
		{
			if (flag3 && next.Name == "Take Control")
			{
				round2.NativeResult = next;
			}
			int survivors = SurvivorCount(round2);
			if (HoldsRoundResult(round2.Kind, round2.Ending, round2.Released, survivors, flag3, fsm.Name, next.Name))
			{
				if (round2.SuppressedResult != next)
				{
					s.ReportFlow("flea", round2.Kind.ToString() + " kept playing at " + fsm.Name + "/" + fsm.ActiveStateName + " -> " + next.Name + "; active=" + survivors);
				}
				round2.SuppressedResult = next;
				return false;
			}
			BeginEnding(round2);
		}
		flag = round2.Ending && fsm.Name == "Dialogue";
		if (flag)
		{
			string name = next.Name;
			bool flag2 = ((name == "Take Hero Control" || name == "End On Ground") ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			round2.ResultGate = next;
			round2.ResultWait = 0f;
		}
		if (flag3)
		{
			if (IsPlayingState(next.Name))
			{
				round2.Played = true;
			}
			if (round2.Admitted && next.Name != fsm.ActiveStateName && (!IsPlayingState(fsm.ActiveStateName) || !IsPlayingState(next.Name)))
			{
				s.ReportFlow("flea", round2.Kind.ToString() + " master " + fsm.ActiveStateName + " -> " + next.Name);
			}
			if (next.Name == "End Fadeout")
			{
				BeginEnding(round2);
				round2.Fading = true;
			}
			if (next.Name == "Inactive")
			{
				BeginEnding(round2);
				round2.Idle = true;
				round2.FadeTime = 0f;
			}
		}
		return true;
	}

	internal bool PrepareNativeRelease(Fsm? source, PlayerSlot player)
	{
		Round round = this.round;
		if (round == null || round.Admitted || source != round.Master || round.Master.ActiveStateName != "Transition To Game" || !round.Members.TryGetValue(player.Index, out Member value) || !Available(value))
		{
			return true;
		}
		return Admit(round, value, (round.PlacedByGame != null) ? round.AuthoredPoint : player.Hero.transform.position);
	}

	internal void CompleteNativeRelease(Fsm? source, PlayerSlot player)
	{
		Round round = this.round;
		if (round != null && round.Admitted && !round.Released && round.Driver?.Player == player && source != null && Belongs(source, round) && !(round.Master.ActiveStateName != "Transition To Game"))
		{
			ReleasePlayers(round);
		}
	}

	internal void TrackNativeControl(Fsm? source, PlayerSlot player, string method)
	{
		Round round = this.round;
		if (round != null && source != null && Belongs(source, round) && round.Members.TryGetValue(player.Index, out Member value))
		{
			if (!player.Hero.controlReqlinquished)
			{
				value.OwnedControl = null;
			}
			else if (method.StartsWith("RelinquishControl", StringComparison.Ordinal))
			{
				value.OwnedControl = HeroController.ControlVersion;
			}
		}
	}

	internal void Tick()
	{
		Round round = this.round;
		if (round == null || s.Manager.isPaused || s.Manager.IsInSceneTransition || s.PanelOpen || s.Inventory.Active)
		{
			return;
		}
		try
		{
			if (!round.Master.Owner || !round.Master.GameObject.activeInHierarchy || round.Master.Finished)
			{
				Recover("native round controller was removed or stopped");
				return;
			}
			if (round.Idle)
			{
				round.FadeTime += Time.deltaTime;
				if (round.FadeTime >= 0.75f)
				{
					FinishIdle(round);
				}
				return;
			}
			if (round.Fading)
			{
				round.FadeTime += Time.deltaTime;
				if (round.FadeTime >= 8f)
				{
					Recover("native fade did not return to idle");
				}
				return;
			}
			if (round.Ending)
			{
				FsmState resultGate = round.ResultGate;
				if ((resultGate != null && resultGate.Fsm.ActiveState == resultGate) || (resultGate == null && round.Master.ActiveStateName == "Take Control"))
				{
					round.ResultWait += Time.deltaTime;
					if (round.ResultWait >= 6f)
					{
						ExitThroughFade(round, "the results dialogue did not advance past " + (resultGate?.Name ?? "Take Control"));
					}
				}
				return;
			}
			FsmState deferredStart = round.DeferredStart;
			if (deferredStart != null)
			{
				if (!round.Released)
				{
					Member placedByGame = round.PlacedByGame;
					if (placedByGame != null && Available(placedByGame) && Admit(round, placedByGame, round.AuthoredPoint))
					{
						ReleasePlayers(round);
					}
				}
				if (round.Released)
				{
					round.DeferredStart = null;
					using (s.Context.Enter(round.Driver?.Player))
					{
						deferredStart.Fsm.SetState(deferredStart.Name);
					}
				}
				else if (Time.timeAsDouble - round.DeferredAt >= 2.0)
				{
					round.DeferredStart = null;
					ExitThroughFade(round, "no native placement or control boundary");
					return;
				}
			}
			if (!round.Released)
			{
				return;
			}
			RefreshLaunchGround(round);
			if (SurvivorGame(round.Kind))
			{
				if (round.Played || (round.Kind == Game.Bounce && round.Master.ActiveStateName != "Transition To Game"))
				{
					CheckFalls(round);
				}
				if (!HasSurvivor(round))
				{
					FinishRound(round);
				}
				else
				{
					RepairInterruptedRound(round);
				}
			}
		}
		catch (Exception ex)
		{
			Recover("round adaptation interrupted: " + ex.GetBaseException().Message);
		}
	}

	private void BeginEnding(Round current)
	{
		current.Ending = true;
		current.SuppressedResult = null;
		ReleaseSeats(current);
	}

	private void FinishRound(Round current)
	{
		FsmState fsmState = current.NativeResult ?? current.Master.GetState("Take Control");
		if (fsmState == null)
		{
			ExitThroughFade(current, "no native result entry after the last player landed");
			return;
		}
		s.ReportFlow("flea", current.Kind.ToString() + " starting native results with no active players");
		BeginEnding(current);
		using (s.Context.Enter(ResultDriver(current)))
		{
			current.Master.SetState(fsmState.Name);
		}
	}

	private void RepairInterruptedRound(Round current)
	{
		if (current.SuppressedResult == null || IsPlayingState(current.Master.ActiveStateName))
		{
			current.StalledTime = 0f;
			return;
		}
		current.StalledTime += Time.deltaTime;
		if (current.StalledTime < 2f)
		{
			return;
		}
		string text = (current.Played ? "Playing" : "Begin Game");
		if ((current.Played ? current.PlayRetried : current.StartRetried) || current.Master.GetState(text) == null)
		{
			ExitThroughFade(current, "native round stalled at " + current.Master.ActiveStateName);
			return;
		}
		if (current.Played)
		{
			current.PlayRetried = true;
		}
		else
		{
			current.StartRetried = true;
		}
		current.StalledTime = 0f;
		s.ReportFlow("flea", current.Kind.ToString() + " resumed native " + text + " after a suppressed finish");
		using (s.Context.Enter(ResultDriver(current)))
		{
			current.Master.SetState(text);
		}
	}

	private void FinishIdle(Round current)
	{
		foreach (Member value in current.Members.Values)
		{
			if (Available(value) && value.Player.Hero.controlReqlinquished && value.OwnedControl == value.Player.ControlVersion)
			{
				Recover("the idle round still owned player control");
				return;
			}
		}
		Clear();
	}

	private PlayerSlot ResultDriver(Round current)
	{
		Member driver = current.Driver;
		if (driver == null || !Available(driver))
		{
			return s.Primary;
		}
		return driver.Player;
	}

	private void ExitThroughFade(Round current, string reason)
	{
		s.ReportFlow("flea", current.Kind.ToString() + " recovery: " + reason);
		BeginEnding(current);
		current.Fading = true;
		if (current.Master.GetState("End Fadeout") == null)
		{
			Recover("native exit is unavailable");
			return;
		}
		using (s.Context.Enter(ResultDriver(current)))
		{
			current.Master.SetState("End Fadeout");
		}
	}

	private bool Admit(Round current, Member driver, Vector3 nativePoint)
	{
		if (current.Admitted)
		{
			return true;
		}
		if (!Available(driver))
		{
			return false;
		}
		Vector3 vector = nativePoint;
		if (current.Kind == Game.Bounce && current.PlacedByGame == null)
		{
			(Fsm, Vector3)? tuple = bouncePad;
			if (tuple.HasValue)
			{
				(Fsm, Vector3) valueOrDefault = tuple.GetValueOrDefault();
				if (valueOrDefault.Item1 == current.Master && s.Landing.FestivalSupport(driver.Player, valueOrDefault.Item2, out var _))
				{
					vector = valueOrDefault.Item2;
				}
			}
		}
		if (!PartyMath.Finite(vector.x) || !PartyMath.Finite(vector.y))
		{
			return false;
		}
		current.Driver = driver;
		PlayerSlot player = driver.Player;
		bool flag = s.Landing.FestivalSupport(player, vector, out var floor2);
		float num = (flag ? floor2 : s.Landing.FestivalFeet(player, vector));
		foreach (Member value in current.Members.Values)
		{
			if (Available(value))
			{
				PlayerSlot player2 = value.Player;
				Vector3 vector2 = vector;
				vector2.z = player2.Hero.transform.position.z;
				float x = vector.x + ((value == driver) ? 0f : ((float)((player2.Index % 2 == 0) ? 1 : (-1)) * (0.5f + (float)player2.Index * 0.18f)));
				value.Point = ((((value != driver) & flag) && s.Landing.FestivalPoint(player2, vector2, x, num, out var point)) ? point : vector2);
				value.Platform = num;
				value.PlacedAtStep = Time.fixedTimeAsDouble;
			}
		}
		foreach (Member value2 in current.Members.Values)
		{
			if (!Available(value2))
			{
				continue;
			}
			PlayerSlot player3 = value2.Player;
			using (s.Context.Enter(player3))
			{
				HeroController hero = player3.Hero;
				Vector3 point2 = value2.Point;
				hero.transform.position = point2;
				hero.Body.position = point2;
				ResetMotion(hero, arg2: false);
				hero.ResetAirMoves();
				hero.ResetHardLandingTimer();
				hero.AffectedByGravity(gravityApplies: true);
				s.SetSimulation(player3, value: true);
				MeshRenderer component = hero.GetComponent<MeshRenderer>();
				if ((bool)component)
				{
					component.enabled = true;
				}
				player3.Actions.ClearInputState();
				Array.Clear(player3.Queue, 0, player3.Queue.Length);
				value2.Placed = true;
			}
		}
		Physics2D.SyncTransforms();
		foreach (Member value3 in current.Members.Values)
		{
			if (value3.Placed)
			{
				RefreshGround(value3);
				LocalSession localSession = s;
				string[] array = new string[8]
				{
					"placed before release for ",
					current.Kind.ToString(),
					" at ",
					null,
					null,
					null,
					null,
					null
				};
				Vector3 point3 = value3.Point;
				array[3] = point3.ToString();
				array[4] = " platform=";
				array[5] = num.ToString();
				array[6] = " grounded=";
				array[7] = value3.GroundedAtLaunch.ToString();
				localSession.ReportFlow("flea", string.Concat(array), value3.Player.Index + 1);
			}
		}
		if ((current.Kind == Game.Bounce) & flag)
		{
			bouncePad = (current.Master, vector);
		}
		current.AdmittedAt = Time.timeAsDouble;
		current.Admitted = true;
		return true;
	}

	private void ReleasePlayers(Round current)
	{
		current.Released = true;
		foreach (Member value in current.Members.Values)
		{
			if (!Available(value) || (current.Admitted && !value.Placed))
			{
				continue;
			}
			PlayerSlot player = value.Player;
			using (s.Context.Enter(player))
			{
				if (player.Hero.controlReqlinquished)
				{
					player.Hero.RegainControl(allowInput: false);
				}
				player.Hero.StartAnimationControl();
			}
		}
		if (current.Admitted)
		{
			s.ReportFlow("flea", "controls released after group placement for " + current.Kind);
		}
	}

	private void RefreshLaunchGround(Round current)
	{
		foreach (Member value in current.Members.Values)
		{
			if (Survives(value) && !value.GroundedAtLaunch)
			{
				HeroController hero = value.Player.Hero;
				float distance = Vector2.Distance(hero.transform.position, value.Point);
				if (MayRestoreGround(Time.fixedTimeAsDouble - value.PlacedAtStep, distance, hero.Body.linearVelocity.y))
				{
					RefreshGround(value);
				}
			}
		}
	}

	private void RefreshGround(Member member)
	{
		PlayerSlot player = member.Player;
		HeroController hero = player.Hero;
		using (s.Context.Enter(player))
		{
			bool flag = s.Landing.FestivalSupport(player, hero.transform.position, out var floor) && Mathf.Abs(floor - member.Platform) < 0.3f;
			if (TouchingGround(hero, arg2: true) || flag)
			{
				Land(hero, arg2: true);
				member.GroundedAtLaunch = true;
				if (flag)
				{
					member.Landing.Observe(member.Platform, floor, Time.fixedTimeAsDouble);
				}
			}
		}
	}

	private void CheckFalls(Round current)
	{
		foreach (Member value in current.Members.Values)
		{
			if (!Survives(value) || Time.fixedTimeAsDouble <= value.PlacedAtStep)
			{
				continue;
			}
			PlayerSlot player = value.Player;
			HeroController hero = player.Hero;
			float? support = null;
			if (hero.Body.simulated && Mathf.Abs(hero.Body.linearVelocity.y) < 0.6f && (current.Kind == Game.Dodge || hero.cState.onGround || TouchingGround(hero, arg2: false)))
			{
				if (s.Landing.FestivalSupport(player, hero.transform.position, out var floor))
				{
					support = floor;
				}
				else if (hero.cState.onGround)
				{
					support = s.Landing.FestivalFeet(player, hero.transform.position);
				}
			}
			double fixedTimeAsDouble = Time.fixedTimeAsDouble;
			if (((current.Kind == Game.Dodge) ? value.Landing.Observe(value.Platform, support, fixedTimeAsDouble) : value.BounceLanding.Observe(value.Platform, support, fixedTimeAsDouble, fixedTimeAsDouble - value.PlacedAtStep, hero.transform.position.x - value.Point.x, hero.transform.position.y - value.Point.y)) && support.HasValue)
			{
				float valueOrDefault = support.GetValueOrDefault();
				Eliminate(current, value, valueOrDefault);
			}
		}
		Member driver = current.Driver;
		if (driver != null && Survives(driver))
		{
			return;
		}
		foreach (Member value2 in current.Members.Values)
		{
			if (Survives(value2))
			{
				current.Driver = value2;
				s.ReportFlow("flea", current.Kind.ToString() + " continues with a survivor", value2.Player.Index + 1);
				break;
			}
		}
	}

	private static int SurvivorCount(Round current)
	{
		int num = 0;
		foreach (Member value in current.Members.Values)
		{
			if (Survives(value))
			{
				num++;
			}
		}
		return num;
	}

	private static bool HasSurvivor(Round current)
	{
		return SurvivorCount(current) > 0;
	}

	private void Eliminate(Round current, Member member, float floor)
	{
		member.Eliminated = true;
		PlayerSlot player = member.Player;
		using (s.Context.Enter(player))
		{
			player.Hero.AddInputBlocker(member);
			member.Locked = true;
			player.Actions.ClearInputState();
			Array.Clear(player.Queue, 0, player.Queue.Length);
			player.Hero.ResetVelocity();
			HeroController hero = player.Hero;
			Rigidbody2D body = hero.Body;
			member.PreviousConstraints = body.constraints;
			member.SeatConstraints = body.constraints | RigidbodyConstraints2D.FreezePositionX | RigidbodyConstraints2D.FreezePositionY;
			body.constraints = member.SeatConstraints;
			member.Standing = (member.Seated = hero.transform.position);
			member.PositionHeld = true;
			tk2dSpriteAnimator component = player.Hero.GetComponent<tk2dSpriteAnimator>();
			if ((bool)component)
			{
				tk2dSpriteAnimationClip tk2dSpriteAnimationClip2 = component.GetClipByName("Sit Ground") ?? component.GetClipByName("Sit");
				if (tk2dSpriteAnimationClip2 != null)
				{
					player.Hero.StopAnimationControlVersioned();
					member.Animation = player.Hero.AnimationControlVersion;
					component.Play(tk2dSpriteAnimationClip2);
					s.Landing.Shape(player, out var size, out var _);
					member.Seated = GroundSitting.Place(hero, member.Standing, floor, size.y);
					hero.transform.position = member.Seated;
					body.position = member.Seated;
				}
			}
			s.ReportFlow("flea", current.Kind.ToString() + " eliminated after landing; active=" + SurvivorCount(current), player.Index + 1);
		}
	}

	internal void Clear()
	{
		Round round = this.round;
		this.round = null;
		if (round != null)
		{
			ReleaseSeats(round);
		}
	}

	internal void Recover(string reason)
	{
		Round round = this.round;
		Clear();
		if (round == null)
		{
			return;
		}
		s.ReportFlow("flea", round.Kind.ToString() + " recovery: " + reason);
		foreach (Member value in round.Members.Values)
		{
			if (!Available(value))
			{
				continue;
			}
			int? ownedControl = value.OwnedControl;
			if (!ownedControl.HasValue)
			{
				continue;
			}
			int valueOrDefault = ownedControl.GetValueOrDefault();
			PlayerSlot player = value.Player;
			try
			{
				using (s.Context.Enter(player))
				{
					if (HeroController.ControlVersion == valueOrDefault && player.Hero.controlReqlinquished && RecoveryControls.CanRestore(player))
					{
						player.Hero.RegainControl(allowInput: false);
					}
				}
			}
			catch (Exception ex)
			{
				s.ReportFlow("flea", "control recovery: " + ex.GetBaseException().Message, player.Index + 1);
			}
		}
	}

	internal void ResetRoom()
	{
		Clear();
		bouncePad = null;
	}

	internal void Retire(PlayerSlot p)
	{
		Round? round = this.round;
		if (round != null && round.Members.TryGetValue(p.Index, out Member value))
		{
			ReleaseSeat(value);
		}
	}

	private void ReleaseSeats(Round previous)
	{
		foreach (Member value in previous.Members.Values)
		{
			ReleaseSeat(value);
		}
	}

	private void ReleaseSeat(Member member)
	{
		if (!member.Locked || !member.Identity.Current || !member.Player.Hero)
		{
			return;
		}
		try
		{
			PlayerSlot player = member.Player;
			using (s.Context.Enter(player))
			{
				member.Locked = false;
				Rigidbody2D body = player.Hero.Body;
				try
				{
					if (member.PositionHeld && (bool)body)
					{
						if (body.constraints == member.SeatConstraints)
						{
							body.constraints = member.PreviousConstraints;
						}
						if ((player.Hero.transform.position - member.Seated).sqrMagnitude < 0.0025f)
						{
							player.Hero.transform.position = member.Standing;
							body.position = member.Standing;
						}
					}
					int? animation = member.Animation;
					if (animation.HasValue)
					{
						int valueOrDefault = animation.GetValueOrDefault();
						player.Hero.StartAnimationControl(valueOrDefault);
					}
				}
				finally
				{
					player.Hero.RemoveInputBlocker(member);
					player.Actions.ClearInputState();
					Array.Clear(player.Queue, 0, player.Queue.Length);
				}
			}
		}
		catch (Exception ex)
		{
			s.ReportFlow("flea", "round control cleanup: " + ex.GetBaseException().Message, member.Player.Index + 1);
		}
	}
}
