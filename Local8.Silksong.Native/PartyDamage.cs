using System;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyDamage
{
	private sealed class Receipt
	{
		internal long Serial;

		internal long Generation;

		internal HealthManager? Target;

		internal HealthManager? Receiver;

		internal string Name = "";

		internal string Route = "";

		internal string Reason = "not-reached";

		internal string Error = "";

		internal string CaptureError = "";

		internal int Source;

		internal int Player;

		internal int Before;

		internal int After;

		internal int Input;

		internal int Scaled;

		internal int Living;

		internal int Difficulty;

		internal int Immunity;

		internal double Raw;

		internal double Factor;

		internal double Multiplier;

		internal float HitMultiplier;

		internal bool Automatic;

		internal bool Hero;

		internal bool Manual;

		internal bool NonLethal;

		internal bool Invincible;

		internal bool Dead;

		internal bool Override;

		internal bool Allowed;

		internal bool Terminal;

		internal bool Done;

		internal float Evasion;

		internal AttackTypes Attack;

		internal EnemyHitEffectsProfile.EffectsTypes Effects;
	}

	private sealed class Name
	{
		internal readonly string Value;

		internal Name(string value)
		{
			Value = value;
		}
	}

	internal readonly struct Observation
	{
		private readonly PartyDamage? owner;

		private readonly PartyDamage? previous;

		private readonly long serial;

		private readonly long prior;

		internal bool Active => owner != null;

		internal Observation(PartyDamage owner, long serial, PartyDamage? previous, long prior)
		{
			this.owner = owner;
			this.serial = serial;
			this.previous = previous;
			this.prior = prior;
		}

		internal void Complete(bool allowed, Exception? error = null)
		{
			if (owner == null)
			{
				return;
			}
			try
			{
				owner.CompleteCombat(serial, allowed, error);
			}
			catch
			{
				owner.combatCaptureErrors++;
			}
			finally
			{
				if (auditOwner == owner && auditSerial == serial)
				{
					auditOwner = previous;
					auditSerial = prior;
				}
			}
		}
	}

	private sealed class TagOrigin
	{
		internal static readonly TagOrigin Player = new TagOrigin();
	}

	private sealed class TagClaim : IDisposable
	{
		internal readonly PartyDamage Owner;

		internal readonly TagDamageTaker Target;

		internal readonly DamageTag Tag;

		internal readonly bool Player;

		internal readonly long Generation;

		internal bool Consumed;

		private readonly TagClaim? previous;

		internal TagClaim(PartyDamage owner, TagDamageTaker target, DamageTag tag, bool player)
		{
			Owner = owner;
			Target = target;
			Tag = tag;
			Player = player;
			Generation = owner.tagGeneration;
			previous = sourceTag;
			sourceTag = this;
		}

		public void Dispose()
		{
			if (sourceTag == this)
			{
				sourceTag = previous;
			}
		}
	}

	internal sealed class TagAddition : IDisposable
	{
		internal readonly PartyDamage Owner;

		internal readonly TagDamageTaker Target;

		internal readonly DamageTag Tag;

		internal readonly bool Player;

		private readonly long generation;

		private readonly TagAddition? previous;

		internal bool Current => generation == Owner.tagGeneration;

		internal TagAddition(PartyDamage owner, TagDamageTaker target, DamageTag tag)
		{
			Owner = owner;
			Target = target;
			Tag = tag;
			generation = owner.tagGeneration;
			bool flag = target.TaggedDamage.TryGetValue(tag, out var value);
			bool flag2 = flag && owner.tagOrigins.TryGetValue(value, out TagOrigin _);
			TagClaim sourceTag = PartyDamage.sourceTag;
			bool flag3 = sourceTag != null && sourceTag.Generation == generation && !sourceTag.Consumed && sourceTag.Owner == owner && (object)sourceTag.Target == target && (object)sourceTag.Tag == tag;
			Player = flag3 && sourceTag.Player && (!flag | flag2);
			if (flag3)
			{
				sourceTag.Consumed = true;
			}
			if (flag)
			{
				owner.tagOrigins.Remove(value);
			}
			previous = addingTag;
			addingTag = this;
		}

		internal void Complete()
		{
			if (Owner.backend.Active && generation == Owner.tagGeneration && Player && Target.TaggedDamage.TryGetValue(Tag, out var value))
			{
				Owner.tagOrigins.Remove(value);
				Owner.tagOrigins.Add(value, TagOrigin.Player);
			}
		}

		public void Dispose()
		{
			if (addingTag == this)
			{
				addingTag = previous;
			}
		}
	}

	private sealed class TagTick : IDisposable
	{
		internal readonly PartyDamage Owner;

		internal readonly HealthManager? Target;

		internal readonly DamageTag Tag;

		internal readonly long Generation;

		private readonly TagTick? previous;

		internal TagTick(PartyDamage owner, HealthManager? target, DamageTag tag)
		{
			Owner = owner;
			Target = target;
			Tag = tag;
			Generation = owner.tagGeneration;
			previous = tickingTag;
			tickingTag = this;
		}

		public void Dispose()
		{
			if (tickingTag == this)
			{
				tickingTag = previous;
			}
		}
	}

	private sealed class NativeBackend : DamageBackend
	{
		private readonly LocalSession session;

		internal override bool Active
		{
			get
			{
				if (session.Bound)
				{
					return LocalSession.Active == session;
				}
				return false;
			}
		}

		internal override LocalSettings Settings => session.Settings;

		internal override bool DiagnosticEnabled => session.Trace?.Enabled ?? false;

		internal override int Living
		{
			get
			{
				int num = 0;
				PlayerSlot[] slots = session.Slots;
				foreach (PlayerSlot playerSlot in slots)
				{
					if (playerSlot.Requested && playerSlot.Ready && !playerSlot.Down && !playerSlot.Suspended && playerSlot.Connected && playerSlot.Error.Length == 0 && session.IsCurrent(playerSlot) && (object)playerSlot.Hero != null && playerSlot.Hero.cState != null && !playerSlot.Hero.cState.dead && playerSlot.Data != null && playerSlot.Data.health > 0)
					{
						num++;
					}
				}
				return Math.Max(1, num);
			}
		}

		internal NativeBackend(LocalSession session)
		{
			this.session = session;
		}

		internal override void RecordCombat(string detail)
		{
			session.Trace?.Record("combat", detail);
		}

		internal override string TargetName(HealthManager target)
		{
			return target.name;
		}

		internal override int SourcePlayer(object? source)
		{
			return (session.Resolve(source)?.Index ?? (-1)) + 1;
		}

		internal override bool Owned(object? source)
		{
			return session.Resolve(source) != null;
		}

		internal override bool Retired(object? source)
		{
			LocalSession localSession = session;
			GameObject body;
			if (source is GameObject gameObject)
			{
				body = gameObject;
			}
			else
			{
				body = ((!(source is Component component) || !component) ? null : component.gameObject);
			}
			return localSession.RetiredSource(body);
		}
	}

	private readonly Receipt?[] receipts = new Receipt[64];

	private long combatSerial;

	private long combatGeneration;

	private long combatCompleted;

	private long combatNoChange;

	private long combatErrors;

	private long combatCaptureErrors;

	private long combatSuppressed;

	private ConditionalWeakTable<HealthManager, Name> combatNames = new ConditionalWeakTable<HealthManager, Name>();

	private int combatLines;

	private int combatAnomalyLines;

	[ThreadStatic]
	private static PartyDamage? auditOwner;

	[ThreadStatic]
	private static long auditSerial;

	private static readonly FieldAccess.InstanceField<HealthManager, HealthManager?> ForwardDamage = FieldAccess.Instance<HealthManager, HealthManager>("sendDamageTo");

	private static readonly FieldAccess.InstanceField<HealthManager, bool> NativeInvincible = FieldAccess.Instance<HealthManager, bool>("invincible");

	private static readonly FieldAccess.InstanceField<HealthManager, bool> NativeDead = FieldAccess.Instance<HealthManager, bool>("isDead");

	private static readonly FieldAccess.InstanceField<HealthManager, bool> NativeOverride = FieldAccess.Instance<HealthManager, bool>("damageOverride");

	private static readonly FieldAccess.InstanceField<HealthManager, float> NativeEvasion = FieldAccess.Instance<HealthManager, float>("evasionByHitRemaining");

	private static readonly FieldAccess.InstanceField<HealthManager, bool>[] Immunities = new string[9] { "immuneToNailAttacks", "immuneToExplosions", "immuneToBeams", "immuneToHunterWeapon", "immuneToCoal", "immuneToTraps", "immuneToWater", "immuneToSpikes", "immuneToLava" }.Select((string n) => FieldAccess.Instance<HealthManager, bool>(n)).ToArray();

	private ConditionalWeakTable<DamageTagInfo, TagOrigin> tagOrigins = new ConditionalWeakTable<DamageTagInfo, TagOrigin>();

	private long tagGeneration;

	private static readonly FieldAccess.InstanceField<HealthManager, TagDamageTaker?> TagTracker = FieldAccess.Instance<HealthManager, TagDamageTaker>("tagDamageTaker");

	[ThreadStatic]
	private static TagClaim? sourceTag;

	[ThreadStatic]
	private static TagAddition? addingTag;

	[ThreadStatic]
	private static TagTick? tickingTag;

	private readonly DamageBackend backend;

	internal int Living => backend.Living;

	internal double Factor
	{
		get
		{
			if (!backend.Active)
			{
				return 1.0;
			}
			return DamageRules.PartyFactor(backend.Settings.Difficulty.Value, backend.Living);
		}
	}

	internal Observation Observe(HealthManager target, HitInstance hit, string route, object? source = null)
	{
		if (!backend.DiagnosticEnabled)
		{
			return default;
		}
		try
		{
			long num = ++combatSerial;
			int num2 = (int)(num % receipts.Length);
			ref Receipt reference = ref receipts[num2];
			Receipt receipt = reference ?? (reference = new Receipt());
			receipt.Serial = num;
			receipt.Generation = combatGeneration;
			receipt.Target = target;
			Receipt receipt2 = receipt;
			bool flag = ((route == "Hit" || route == "TakeDamage") ? true : false);
			receipt2.Receiver = (flag ? (ForwardDamage.Get(target) ?? target) : target);
			if (!combatNames.TryGetValue(target, out Name value))
			{
				string value2 = target.GetType().Name;
				try
				{
					value2 = TraceBuffer.Bounded(backend.TargetName(target), 96);
				}
				catch
				{
					combatCaptureErrors++;
				}
				combatNames.Add(target, value = new Name(value2));
			}
			receipt.Name = value.Value;
			if (source == null)
			{
				source = hit.Source;
			}
			receipt.Route = route;
			receipt.Source = ((source != null) ? RuntimeHelpers.GetHashCode(source) : 0);
			receipt.Player = 0;
			receipt.CaptureError = "";
			try
			{
				receipt.Player = backend.SourcePlayer(source);
			}
			catch (Exception ex)
			{
				combatCaptureErrors++;
				receipt.CaptureError = "source:" + ex.GetType().Name;
			}
			receipt.Attack = hit.AttackType;
			receipt.Effects = hit.HitEffectsType;
			receipt.Before = (receipt.After = receipt.Receiver.hp);
			receipt.Input = hit.DamageDealt;
			receipt.HitMultiplier = hit.Multiplier;
			receipt.Hero = hit.IsHeroDamage;
			receipt.Manual = hit.IsManualTrigger;
			receipt.NonLethal = hit.NonLethal;
			receipt.Automatic = true;
			receipt.Difficulty = backend.Settings.Difficulty.Value;
			receipt.Multiplier = 1.0;
			receipt.Living = -1;
			receipt.Factor = double.NaN;
			try
			{
				receipt.Living = backend.Living;
				receipt.Factor = (backend.Active ? DamageRules.PartyFactor(receipt.Difficulty, receipt.Living) : 1.0);
			}
			catch (Exception ex2)
			{
				combatCaptureErrors++;
				receipt.CaptureError = receipt.CaptureError + " count:" + ex2.GetType().Name;
			}
			receipt.Raw = 0.0;
			receipt.Scaled = 0;
			receipt.Reason = "not-reached";
			receipt.Error = "";
			receipt.Terminal = (receipt.Done = (receipt.Allowed = false));
			receipt.Invincible = NativeInvincible.Get(target);
			receipt.Dead = NativeDead.Get(target);
			receipt.Override = NativeOverride.Get(target);
			receipt.Evasion = NativeEvasion.Get(target);
			receipt.Immunity = 0;
			for (int i = 0; i < Immunities.Length; i++)
			{
				if (Immunities[i].Get(target))
				{
					receipt.Immunity |= 1 << i;
				}
			}
			Observation result = new Observation(this, num, auditOwner, auditSerial);
			auditOwner = this;
			auditSerial = num;
			return result;
		}
		catch
		{
			combatCaptureErrors++;
			return default;
		}
	}

	internal Observation ObserveEffect(HealthManager target, int amount, object source)
	{
		Observation result = Observe(target, default, "Ticker", source);
		if (!result.Active)
		{
			return result;
		}
		if (auditOwner == this && auditSerial > 0)
		{
			Receipt receipt = receipts[(int)(auditSerial % receipts.Length)];
			if (receipt != null && receipt.Serial == auditSerial && (object)receipt.Target == target && receipt.Route == "Ticker")
			{
				receipt.Input = amount;
			}
		}
		return result;
	}

	private void ObserveTerminal(double raw, int scaled, double factor, string reason)
	{
		if (auditOwner == this && auditSerial > 0)
		{
			Receipt receipt = receipts[(int)(auditSerial % receipts.Length)];
			if (receipt != null && receipt.Serial == auditSerial && receipt.Generation == combatGeneration && !receipt.Done)
			{
				receipt.Raw = raw;
				receipt.Scaled = scaled;
				receipt.Factor = factor;
				receipt.Reason = reason;
				receipt.Terminal = true;
			}
		}
	}

	private void CompleteCombat(long serial, bool allowed, Exception? error)
	{
		Receipt receipt = receipts[(int)(serial % receipts.Length)];
		if (receipt == null || receipt.Serial != serial || receipt.Generation != combatGeneration || receipt.Done)
		{
			return;
		}
		receipt.Done = true;
		receipt.Allowed = allowed;
		receipt.After = receipt.Receiver.hp;
		combatCompleted++;
		if (error != null)
		{
			combatErrors++;
			receipt.Error = TraceBuffer.Bounded(error.GetType().Name + ": " + error.Message, 180);
		}
		bool flag = allowed && receipt.Input > 0 && receipt.Before == receipt.After;
		if (flag)
		{
			combatNoChange++;
		}
		if ((combatLines < 96 || ((((error != null) | flag) || !allowed) && combatAnomalyLines < 32) || (serial % 256 == 0L && combatLines < 160)) && backend.DiagnosticEnabled)
		{
			if (combatLines >= 96)
			{
				combatAnomalyLines++;
			}
			combatLines++;
			backend.RecordCombat("id=" + serial + " route=" + receipt.Route + " target=" + receipt.Name + "#" + RuntimeHelpers.GetHashCode(receipt.Target) + " receiver=" + RuntimeHelpers.GetHashCode(receipt.Receiver) + " source=" + receipt.Source + " owner=P" + receipt.Player + " kind=" + receipt.Attack.ToString() + " effects=" + receipt.Effects.ToString() + " input=" + receipt.Input + " hitMult=" + receipt.HitMultiplier.ToString("R", CultureInfo.InvariantCulture) + " hero=" + receipt.Hero + " manual=" + receipt.Manual + " living=" + receipt.Living + " auto=" + receipt.Automatic + " difficulty=" + receipt.Difficulty + " manualMult=" + receipt.Multiplier.ToString("R", CultureInfo.InvariantCulture) + " factor=" + receipt.Factor.ToString("R", CultureInfo.InvariantCulture) + " terminal=" + receipt.Terminal + " raw=" + receipt.Raw.ToString("R", CultureInfo.InvariantCulture) + " final=" + receipt.Scaled + " reason=" + receipt.Reason + " hp=" + receipt.Before + "->" + receipt.After + " allowed=" + allowed + " invincible=" + receipt.Invincible + " immuneMask=" + receipt.Immunity + " dead=" + receipt.Dead + " evasion=" + receipt.Evasion.ToString("R", CultureInfo.InvariantCulture) + " nonlethal=" + receipt.NonLethal + " override=" + receipt.Override + " error=" + receipt.Error + " capture=" + receipt.CaptureError);
		}
		else
		{
			combatSuppressed++;
		}
	}

	private void ResetCombat()
	{
		combatGeneration++;
		Array.Clear(receipts, 0, receipts.Length);
		combatNames = new ConditionalWeakTable<HealthManager, Name>();
		combatLines = (combatAnomalyLines = 0);
		if (auditOwner == this)
		{
			auditOwner = null;
			auditSerial = 0L;
		}
	}

	internal object CombatSnapshot()
	{
		return new
		{
			attempts = combatSerial,
			completed = combatCompleted,
			unchangedPositive = combatNoChange,
			exceptions = combatErrors,
			captureErrors = combatCaptureErrors,
			suppressed = combatSuppressed,
			recent = (from r in receipts
				where r != null
				orderby r.Serial
				select new
				{
					r.Serial, r.Route, r.Name, r.Player, r.Source, r.Attack, r.Effects, r.Input, r.HitMultiplier, r.Automatic,
					r.Difficulty, r.Multiplier, r.Living, r.Factor, r.Terminal, r.Raw, r.Scaled, r.Reason, r.Before, r.After,
					r.Allowed, r.Invincible, r.Immunity, r.Evasion, r.Dead, r.NonLethal, r.Override, r.Done, r.Error, r.CaptureError
				}).ToArray()
		};
	}

	internal void ResetTags()
	{
		tagGeneration++;
		tagOrigins = new ConditionalWeakTable<DamageTagInfo, TagOrigin>();
		ResetCombat();
	}

	internal bool ProvesPlayer(HitInstance hit, object? source = null)
	{
		if (backend.Active && !hit.IsManualTrigger && !backend.Retired(hit.Source))
		{
			if (!hit.IsHeroDamage && !backend.Owned(hit.Source))
			{
				if (source != null && !backend.Retired(source))
				{
					return backend.Owned(source);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal void AddTag(TagDamageTaker target, DamageTag tag, int amount, HitInstance hit, object? source = null)
	{
		using (new TagClaim(this, target, tag, ProvesPlayer(hit, source)))
		{
			backend.AddTag(target, tag, amount);
		}
	}

	internal void AddTag(HealthManager target, DamageTag tag, int amount, HitInstance hit, object? source = null)
	{
		TagDamageTaker tagDamageTaker = TagTracker.Get(target);
		if ((object)tagDamageTaker != null)
		{
			AddTag(tagDamageTaker, tag, amount, hit, source);
		}
		else
		{
			target.AddDamageTagToStack(tag, amount);
		}
	}

	internal TagAddition ObserveTag(TagDamageTaker target, DamageTag tag)
	{
		return new TagAddition(this, target, tag);
	}

	private bool PlayerTag(HealthManager target, DamageTag tag)
	{
		if (!backend.Active)
		{
			return false;
		}
		TagDamageTaker tagDamageTaker = TagTracker.Get(target);
		if ((object)tagDamageTaker == null)
		{
			return false;
		}
		TagAddition tagAddition = addingTag;
		if (tagAddition != null && tagAddition.Owner == this && (object)tagAddition.Target == tagDamageTaker && (object)tagAddition.Tag == tag)
		{
			if (tagAddition.Player)
			{
				return tagAddition.Current;
			}
			return false;
		}
		TagOrigin value2;
		if (tagDamageTaker.TaggedDamage.TryGetValue(tag, out var value))
		{
			return tagOrigins.TryGetValue(value, out value2);
		}
		return false;
	}

	internal IDisposable EnterTag(ITagDamageTakerOwner owner, DamageTag tag)
	{
		return new TagTick(this, owner as HealthManager, tag);
	}

	internal HitInstance QualifyTag(HealthManager target, HitInstance hit)
	{
		TagTick tagTick = tickingTag;
		if (tagTick != null && tagTick.Generation == tagGeneration && tagTick.Owner == this && (object)tagTick.Target == target && (object)hit.Source == null && !hit.IsManualTrigger && PlayerTag(target, tagTick.Tag))
		{
			hit.IsHeroDamage = true;
		}
		return hit;
	}

	internal PartyDamage(LocalSession session)
		: this(new NativeBackend(session))
	{
	}

	internal PartyDamage(DamageBackend backend)
	{
		this.backend = backend;
	}

	internal int Scale(int damage, HitInstance hit)
	{
		double factor = Factor;
		string text;
		if (damage <= 0)
		{
			text = "native-zero-or-negative";
		}
		else if (factor == 1.0)
		{
			text = "native-factor";
		}
		else if (hit.IsManualTrigger)
		{
			text = "manual-trigger";
		}
		else if (backend.Retired(hit.Source))
		{
			text = "retired-source";
		}
		else
		{
			text = ((hit.IsHeroDamage || backend.Owned(hit.Source)) ? "scaled" : "unattributed-source");
		}
		int num = ((text == "scaled") ? DamageRules.Scale(damage, factor) : damage);
		ObserveTerminal(damage, num, factor, text);
		return num;
	}

	internal bool TryScaleLarge(float value, HitInstance hit, out int result)
	{
		result = 0;
		double factor = Factor;
		if (value < 2.1474836E+09f || float.IsInfinity(value) || float.IsNaN(value) || factor == 1.0 || hit.IsManualTrigger || backend.Retired(hit.Source) || (!hit.IsHeroDamage && !backend.Owned(hit.Source)))
		{
			return false;
		}
		result = (int)Math.Max(1.0, Math.Min(2147482647.0, Math.Round(Math.Round(value, MidpointRounding.ToEven) * factor, MidpointRounding.ToEven)));
		ObserveTerminal(value, result, factor, "large-scaled");
		return true;
	}

	internal int ScaleEffect(int damage, Component source)
	{
		double factor = Factor;
		string text;
		if (damage <= 0)
		{
			text = "native-zero-or-negative";
		}
		else if (factor == 1.0)
		{
			text = "native-factor";
		}
		else if (backend.Retired(source))
		{
			text = "retired-source";
		}
		else
		{
			text = (backend.Owned(source) ? "scaled-effect" : "unattributed-source");
		}
		int num = ((text == "scaled-effect") ? DamageRules.Scale(damage, factor) : damage);
		ObserveTerminal(damage, num, factor, text);
		return num;
	}

	internal object Snapshot()
	{
		return new
		{
			automatic = true,
			difficulty = backend.Settings.Difficulty.Value,
			multiplier = 1,
			living = Living,
			factor = Factor,
			combat = CombatSnapshot()
		};
	}
}
