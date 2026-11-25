using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Local8.Silksong.Core;
using Local8.Silksong.Diagnostics;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class PartyAppearance : IDisposable
{
	private sealed class Binding
	{
		internal GameObject Root;

		internal ActorMarker Owner;

		internal tk2dBaseSprite? Sprite;

		internal Renderer Renderer;

		internal AppearanceMaterials<Material> Materials;

		internal readonly List<MaterialState> Slots = new List<MaterialState>();

		internal bool Body;

		internal bool EventBody;

		internal bool Attack;

		internal bool NativePreference;

		internal bool NativeKeywords;

		internal int Color;

		internal int MaterialCount;

		internal ClothColor Intent;

		internal float Strength;

		internal string State = "pending";
	}

	private sealed class MaterialState
	{
		internal Material? Source;

		internal int Mask = -1;

		internal string State = "pending";

		internal string LastGap = "";

		internal string? LastGapSprite;
	}

	private sealed class NativeMaterials : AppearanceMaterialBackend<Material>
	{
		private readonly PartyAppearance owner;

		private readonly Actor actor;

		private readonly Binding binding;

		internal override bool Available => binding.Renderer;

		internal override bool Current
		{
			get
			{
				if (LocalSession.Active == owner.s && Owned(binding, actor))
				{
					return owner.s.IsCurrent(binding.Owner.Slot);
				}
				return false;
			}
		}

		internal NativeMaterials(PartyAppearance owner, Actor actor, Binding binding)
		{
			this.owner = owner;
			this.actor = actor;
			this.binding = binding;
		}

		internal override void Read(List<Material> materials)
		{
			binding.Renderer.GetSharedMaterials(materials);
			binding.MaterialCount = materials.Count;
		}

		internal override void Write(List<Material> materials)
		{
			binding.Renderer.SetSharedMaterials(materials);
		}

		internal override Material? Tint(int index, Material? source)
		{
			while (binding.Slots.Count <= index)
			{
				binding.Slots.Add(new MaterialState());
			}
			MaterialState materialState = binding.Slots[index];
			materialState.Source = source;
			materialState.Mask = -1;
			Material result;
			if (binding.NativePreference)
			{
				materialState.State = "native preference";
				result = source;
			}
			else if (binding.NativeKeywords)
			{
				materialState.State = "native keyword effect";
				result = source;
			}
			else
			{
				result = owner.Apply(actor, binding, materialState, source, binding.Color, binding.Intent, binding.Strength);
			}
			return owner.ApplyReveal(actor, binding, materialState, source, result);
		}
	}

	private sealed class OwnedMaterial
	{
		internal Material Material;

		internal Material Source;

		internal Texture? SourceAtlas;

		internal Shader SourceShader;

		internal int Mask;

		internal int Frame = -1;

		internal int Color = -1;

		internal float Strength = -1f;
	}

	private sealed class Actor
	{
		internal RevealLease? Reveal;

		internal ActorHandle Handle;

		internal float NextDiscovery;

		internal int DiscoveryRoot;

		internal readonly List<Binding> Bindings = new List<Binding>();

		internal readonly List<OwnedMaterial> Materials = new List<OwnedMaterial>();

		internal readonly HashSet<GameObject> Roots = new HashSet<GameObject>(ReferenceComparer<GameObject>.Instance);

		internal readonly HashSet<Material> UsedMaterials = new HashSet<Material>(ReferenceComparer<Material>.Instance);

		internal readonly List<GameObject> DiscoveryRoots = new List<GameObject>();

		internal readonly Dictionary<string, string> Gaps = new Dictionary<string, string>(StringComparer.Ordinal);

		internal bool GapsTruncated;
	}

	private static class Properties
	{
		internal static readonly int Mask = Shader.PropertyToID("_CloakMaskTex");

		internal static readonly int Hue = Shader.PropertyToID("_TargetHue");

		internal static readonly int Saturation = Shader.PropertyToID("_TargetSat");

		internal static readonly int Value = Shader.PropertyToID("_TargetVal");

		internal static readonly int Strength = Shader.PropertyToID("_Strength");
	}

	internal sealed class RevealLease : IDisposable
	{
		private readonly PartyAppearance owner;

		private readonly ActorPreparation identity;

		private readonly int index;

		internal float Opacity;

		internal bool Current => identity.Current;

		internal bool Attached
		{
			get
			{
				if (Current)
				{
					return owner.actors[index]?.Reveal == this;
				}
				return false;
			}
		}

		internal RevealLease(PartyAppearance owner, PlayerSlot p)
		{
			this.owner = owner;
			index = p.Index;
			identity = new ActorPreparation(owner.s, p);
		}

		internal void Show(float opacity)
		{
			if (Attached)
			{
				Opacity = Mathf.Clamp01(opacity);
			}
		}

		public void Dispose()
		{
			owner.EndReveal(this);
		}
	}

	private readonly HashSet<tk2dSpriteAnimationClip> preparedClips = new HashSet<tk2dSpriteAnimationClip>();

	private readonly LocalSession s;

	private readonly Actor?[] actors = new Actor[8];

	private readonly LiveClothMasks liveMasks = new LiveClothMasks();

	private static readonly FieldAccess.InstanceField<tk2dSprite, List<string>?> SpriteKeywords = FieldAccess.Instance<tk2dSprite, List<string>>("materialKeywords");

	private readonly Texture2D?[] masks = new Texture2D[27];

	private readonly bool[] maskFailed = new bool[27];

	private readonly bool[] requested = new bool[27];

	private Shader? shader;

	private bool attempted;

	private bool ownsShader;

	private bool disposed;

	private bool installed;

	private int lastPump = -1;

	private int lastDraw = -1;

	private int lastMainDraw = -1;

	private int discovery;

	private float nextDiscovery;

	internal string LastError = "";

	internal static bool RequiresNativeVariant(IReadOnlyList<string>? keywords, bool body = false)
	{
		if (keywords == null)
		{
			return false;
		}
		foreach (string keyword in keywords)
		{
			if (keyword != "CAN_LERP_AMBIENT" && (!body || !(keyword == "BLACKTHREAD")))
			{
				return true;
			}
		}
		return false;
	}

	internal PartyAppearance(LocalSession session)
	{
		s = session;
	}

	internal RevealLease BeginReveal(PlayerSlot p)
	{
		Register(p);
		Actor actor = actors[p.Index];
		if (actor == null || actor.Handle != p.Handle)
		{
			throw new InvalidOperationException("Rescue appearance has no current body");
		}
		actor.Reveal?.Dispose();
		return actor.Reveal = new RevealLease(this, p);
	}

	internal RevealLease? BeginBlink(PlayerSlot p)
	{
		Register(p);
		Actor actor = actors[p.Index];
		if (actor == null || actor.Handle != p.Handle)
		{
			return null;
		}
		RevealLease? reveal = actor.Reveal;
		if (reveal != null && reveal.Current)
		{
			return null;
		}
		actor.Reveal?.Dispose();
		return actor.Reveal = new RevealLease(this, p);
	}

	private void EndReveal(RevealLease lease)
	{
		Actor[] array = actors;
		foreach (Actor actor in array)
		{
			if (actor == null || actor.Reveal != lease)
			{
				continue;
			}
			actor.Reveal = null;
			foreach (Binding binding in actor.Bindings)
			{
				if (binding.Body)
				{
					Restore(binding);
				}
			}
		}
	}

	private bool Revealing()
	{
		Actor[] array = actors;
		foreach (Actor obj in array)
		{
			if (obj != null && obj.Reveal?.Current == true)
			{
				return true;
			}
		}
		return false;
	}

	internal static Color RevealColor(Color native, float opacity)
	{
		return new Color(native.r, native.g, native.b, native.a * Mathf.Clamp01(opacity));
	}

	private Material? ApplyReveal(Actor actor, Binding binding, MaterialState slot, Material? source, Material? result)
	{
		if (!binding.Body || !source || !result || !source.HasProperty("_Color"))
		{
			return result;
		}
		RevealLease? reveal = actor.Reveal;
		float num = ((reveal != null && reveal.Current) ? actor.Reveal.Opacity : 1f);
		if ((object)source == result)
		{
			if (num >= 1f)
			{
				return result;
			}
			if (!Native(source))
			{
				slot.State = "rescue shader unavailable";
				return result;
			}
			OwnedMaterial ownedMaterial = null;
			foreach (OwnedMaterial material in actor.Materials)
			{
				if (material.Mask == -3 && (object)material.Source == source && (object)material.SourceShader == source.shader)
				{
					ownedMaterial = material;
					break;
				}
			}
			if (ownedMaterial == null)
			{
				if (actor.Materials.Count >= 256)
				{
					slot.State = "material budget";
					return result;
				}
				ownedMaterial = new OwnedMaterial
				{
					Source = source,
					SourceShader = source.shader,
					Mask = -3,
					Material = new Material(source)
					{
						name = "Local8.Rescue · " + source.name,
						hideFlags = HideFlags.HideAndDontSave
					}
				};
				actor.Materials.Add(ownedMaterial);
			}
			result = ownedMaterial.Material;
			result.CopyPropertiesFromMaterial(source);
			slot.State = "rescue reveal";
		}
		result.SetColor("_Color", RevealColor(source.GetColor("_Color"), num));
		return result;
	}

	internal void Register(PlayerSlot player)
	{
		if (disposed || (object)player.Hero == null || !player.Hero)
		{
			return;
		}
		Actor actor = actors[player.Index];
		if (actor == null || actor.Handle != player.Handle)
		{
			Retire(player);
			actor = new Actor
			{
				Handle = player.Handle
			};
			actors[player.Index] = actor;
		}
		if (s.Settings.TintPlayers.Value && !s.Settings.OriginalCloth(player.Index))
		{
			for (int i = 0; i < 4; i++)
			{
				requested[i] = true;
			}
		}
		RegisterRoot(player, player.Hero.gameObject);
	}

	internal void RegisterRoot(PlayerSlot player, GameObject root)
	{
		if (disposed || !root || !s.IsCurrent(player))
		{
			return;
		}
		Actor actor = actors[player.Index];
		if (actor == null || actor.Handle != player.Handle)
		{
			Register(player);
			actor = actors[player.Index];
		}
		if (actor == null || actor.Handle != player.Handle)
		{
			return;
		}
		Actor[] array = actors;
		foreach (Actor actor2 in array)
		{
			if (actor2 != null && actor2 != actor && actor2.Roots.Contains(root))
			{
				Detach(actor2, root);
			}
		}
		if (!actor.Roots.Contains(root) && actor.Roots.Count >= 512)
		{
			LastError = "Tela: límite de efectos personales.";
			return;
		}
		bool flag = actor.Roots.Add(root);
		bool flag2 = (object)root == player.Hero.gameObject;
		if (flag)
		{
			actor.DiscoveryRoots.Add(root);
		}
		if (!(!flag & flag2) || !(Time.unscaledTime < actor.NextDiscovery))
		{
			if (flag2)
			{
				actor.NextDiscovery = Time.unscaledTime + 0.7f;
			}
			Discover(actor, root, player);
		}
	}

	private void Discover(Actor actor, GameObject root, PlayerSlot player)
	{
		tk2dSprite component = player.Hero.GetComponent<tk2dSprite>();
		tk2dBaseSprite[] componentsInChildren = root.GetComponentsInChildren<tk2dBaseSprite>(includeInactive: true);
		Renderer[] componentsInChildren2 = root.GetComponentsInChildren<Renderer>(includeInactive: true);
		ActorMarker component2 = root.GetComponent<ActorMarker>();
		bool flag = s.Settings.TintPlayers.Value && !s.Settings.OriginalCloth(player.Index);
		int num = componentsInChildren.Length;
		Renderer[] array;
		if ((bool)component2 && component2.IsBodyVisual)
		{
			array = componentsInChildren2;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] is SpriteRenderer)
				{
					num++;
				}
			}
		}
		tk2dBaseSprite[] array2 = componentsInChildren;
		foreach (tk2dBaseSprite tk2dBaseSprite2 in array2)
		{
			if ((bool)tk2dBaseSprite2)
			{
				Renderer component3 = tk2dBaseSprite2.GetComponent<Renderer>();
				if ((bool)component3)
				{
					bool flag2 = (object)tk2dBaseSprite2 == component;
					bool eventBody = (bool)component2 && IsBodyFrame(component2, component3, tk2dBaseSprite2, num == 1);
					Binding binding = Add(actor, component3, tk2dBaseSprite2, flag2, eventBody);
					QueueMask(component3, tk2dBaseSprite2, flag && (flag2 || (binding?.EventBody ?? false)));
				}
			}
		}
		array = componentsInChildren2;
		foreach (Renderer renderer in array)
		{
			if ((bool)renderer && !renderer.GetComponent<tk2dBaseSprite>())
			{
				ActorMarker componentInParent = renderer.GetComponentInParent<ActorMarker>();
				if (renderer is SpriteRenderer || ((bool)componentInParent && AttackVisual(renderer, componentInParent)))
				{
					bool eventBody2 = renderer is SpriteRenderer && (bool)component2 && component2.IsBodyVisual && (num == 1 || renderer.gameObject == root);
					Binding binding2 = Add(actor, renderer, null, body: false, eventBody2);
					QueueMask(renderer, null, flag && (binding2?.EventBody ?? false));
				}
			}
		}
	}

	private static bool CharacterCollection(tk2dSpriteCollectionData? collection)
	{
		if ((bool)collection)
		{
			if (!(collection.name == "Knight") && !(collection.name == "Player Prefab"))
			{
				return collection.name.StartsWith("Hornet", StringComparison.Ordinal);
			}
			return true;
		}
		return false;
	}

	private static bool IsBodyFrame(ActorMarker owner, Renderer renderer, tk2dBaseSprite sprite, bool singleVisual)
	{
		if (!owner.IsBodyVisual || (!singleVisual && !(renderer.gameObject == owner.gameObject) && !CharacterCollection(sprite.Collection)))
		{
			if (owner.IsBody)
			{
				return CharacterCollection(sprite.Collection);
			}
			return false;
		}
		return true;
	}

	private void QueueMask(Renderer renderer, tk2dBaseSprite? sprite, bool adaptive = false)
	{
		if (!s.Settings.TintPlayers.Value)
		{
			return;
		}
		Material sharedMaterial = renderer.sharedMaterial;
		if (!sharedMaterial || !Native(sharedMaterial))
		{
			return;
		}
		Texture texture = Atlas(renderer, sharedMaterial);
		if ((bool)texture)
		{
			int num = ClothColor.Mask(((bool)sprite && (bool)sprite.Collection) ? sprite.Collection.name : "Texture2D", spriteName: SpriteName(renderer, sprite), texture: texture.name, width: texture.width, height: texture.height, materialName: sharedMaterial.name);
			if (num >= 0)
			{
				requested[num] = true;
			}
			else if (adaptive && renderer.gameObject.activeInHierarchy && texture is Texture2D source)
			{
				liveMasks.Request(source, out string _);
			}
		}
	}

	private void PrepareClip(tk2dSpriteAnimationClip? clip)
	{
		if (clip?.frames == null || preparedClips.Count >= 512 || !preparedClips.Add(clip))
		{
			return;
		}
		for (int i = 0; i < Math.Min(clip.frames.Length, 120); i++)
		{
			tk2dSpriteAnimationFrame tk2dSpriteAnimationFrame2 = clip.frames[i];
			tk2dSpriteCollectionData tk2dSpriteCollectionData2 = tk2dSpriteAnimationFrame2?.spriteCollection;
			if (!tk2dSpriteCollectionData2 || tk2dSpriteCollectionData2.spriteDefinitions == null || (uint)tk2dSpriteAnimationFrame2.spriteId >= (uint)tk2dSpriteCollectionData2.spriteDefinitions.Length)
			{
				continue;
			}
			tk2dSpriteDefinition tk2dSpriteDefinition2 = tk2dSpriteCollectionData2.spriteDefinitions[tk2dSpriteAnimationFrame2.spriteId];
			if (tk2dSpriteDefinition2 == null)
			{
				continue;
			}
			Material material = (tk2dSpriteDefinition2.materialInst ? tk2dSpriteDefinition2.materialInst : tk2dSpriteDefinition2.material);
			if (!material || !Native(material))
			{
				continue;
			}
			Texture mainTexture = material.mainTexture;
			if ((bool)mainTexture)
			{
				int num = ClothColor.Mask(tk2dSpriteCollectionData2.name, mainTexture.name, mainTexture.width, mainTexture.height, tk2dSpriteDefinition2.name, material.name);
				if (num >= 0)
				{
					requested[num] = true;
				}
			}
		}
	}

	internal void AnimationStarted(PlayerSlot p, tk2dBaseSprite sprite, tk2dSpriteAnimationClip? clip = null)
	{
		if (disposed || !s.IsCurrent(p) || !sprite)
		{
			return;
		}
		Actor actor = actors[p.Index];
		if (actor == null || actor.Handle != p.Handle)
		{
			Register(p);
			actor = actors[p.Index];
		}
		if (actor == null)
		{
			return;
		}
		ActorMarker componentInParent = sprite.GetComponentInParent<ActorMarker>();
		if (!componentInParent || componentInParent.Slot != p || componentInParent.Handle != p.Handle)
		{
			return;
		}
		GameObject gameObject = componentInParent.gameObject;
		if (!actor.Roots.Contains(gameObject))
		{
			RegisterRoot(p, gameObject);
		}
		Renderer component = sprite.GetComponent<Renderer>();
		if ((bool)component)
		{
			Binding binding = Add(actor, component, sprite, (object)sprite == p.Hero.GetComponent<tk2dSprite>(), IsBodyFrame(componentInParent, component, sprite, singleVisual: false));
			bool flag = binding != null && (binding.Body || binding.EventBody) && s.Settings.TintPlayers.Value && !s.Settings.OriginalCloth(p.Index);
			QueueMask(component, sprite, flag);
			if (flag)
			{
				PrepareClip(clip);
			}
		}
	}

	internal void FrameChanged(PlayerSlot p, tk2dBaseSprite sprite)
	{
		if (disposed || !s.IsCurrent(p) || !sprite)
		{
			return;
		}
		Actor actor = actors[p.Index];
		if (actor == null || actor.Handle != p.Handle)
		{
			AnimationStarted(p, sprite);
			return;
		}
		foreach (Binding binding in actor.Bindings)
		{
			if ((object)binding.Sprite == sprite)
			{
				bool adaptive = (binding.Body || binding.EventBody) && !s.Settings.OriginalCloth(p.Index);
				QueueMask(binding.Renderer, sprite, adaptive);
				return;
			}
		}
		AnimationStarted(p, sprite);
	}

	private Binding? Add(Actor actor, Renderer renderer, tk2dBaseSprite? sprite, bool body, bool eventBody)
	{
		ActorMarker componentInParent = renderer.GetComponentInParent<ActorMarker>();
		if (!componentInParent || componentInParent.Handle != actor.Handle)
		{
			return null;
		}
		bool flag = !body && AttackVisual(renderer, componentInParent);
		foreach (Binding binding2 in actor.Bindings)
		{
			if ((object)binding2.Renderer == renderer)
			{
				bool flag2 = (object)binding2.Owner == componentInParent;
				binding2.Root = componentInParent.gameObject;
				binding2.Owner = componentInParent;
				binding2.Sprite = sprite;
				binding2.Body = body;
				binding2.EventBody = !flag && (eventBody || (flag2 && componentInParent.IsBodyVisual && binding2.EventBody));
				binding2.Attack = flag;
				return binding2;
			}
		}
		if (actor.Bindings.Count >= 1024)
		{
			return null;
		}
		Binding binding = new Binding
		{
			Root = componentInParent.gameObject,
			Owner = componentInParent,
			Renderer = renderer,
			Sprite = sprite,
			Body = body,
			EventBody = (!flag & eventBody),
			Attack = flag
		};
		binding.Materials = new AppearanceMaterials<Material>(new NativeMaterials(this, actor, binding));
		actor.Bindings.Add(binding);
		return binding;
	}

	private static bool AttackVisual(Renderer renderer, ActorMarker marker)
	{
		Transform transform = renderer.transform;
		while ((bool)transform && transform != marker.transform)
		{
			if ((bool)transform.GetComponent<DamageEnemies>() || (bool)transform.GetComponent<NailAttackBase>())
			{
				return true;
			}
			transform = transform.parent;
		}
		if (!marker.IsBody && !marker.IsBodyVisual)
		{
			if (!marker.GetComponentInChildren<DamageEnemies>(includeInactive: true))
			{
				return marker.GetComponentInChildren<NailAttackBase>(includeInactive: true);
			}
			return true;
		}
		return false;
	}

	private static bool Owned(Binding binding, Actor actor)
	{
		if ((bool)binding.Renderer && (bool)binding.Root && (bool)binding.Owner && binding.Owner.Handle == actor.Handle && binding.Owner.Slot != null && binding.Owner.Slot.Handle == actor.Handle)
		{
			return binding.Renderer.transform.IsChildOf(binding.Root.transform);
		}
		return false;
	}

	internal void DetachRoot(GameObject root)
	{
		Actor[] array = actors;
		foreach (Actor actor in array)
		{
			if (actor != null)
			{
				Detach(actor, root);
			}
		}
	}

	private static void Detach(Actor actor, GameObject root)
	{
		if (!actor.Roots.Remove(root))
		{
			return;
		}
		actor.DiscoveryRoots.Remove(root);
		for (int num = actor.Bindings.Count - 1; num >= 0; num--)
		{
			if ((object)actor.Bindings[num].Root == root)
			{
				Restore(actor.Bindings[num]);
				actor.Bindings.RemoveAt(num);
			}
		}
		Prune(actor);
	}

	private static void Prune(Actor actor)
	{
		HashSet<Material> usedMaterials = actor.UsedMaterials;
		usedMaterials.Clear();
		foreach (Binding binding in actor.Bindings)
		{
			binding.Materials.AppliedTo(usedMaterials);
		}
		for (int num = actor.Materials.Count - 1; num >= 0; num--)
		{
			OwnedMaterial ownedMaterial = actor.Materials[num];
			if (!usedMaterials.Contains(ownedMaterial.Material))
			{
				if ((bool)ownedMaterial.Material)
				{
					UnityEngine.Object.Destroy(ownedMaterial.Material);
				}
				actor.Materials.RemoveAt(num);
			}
		}
		usedMaterials.Clear();
	}

	private static bool Native(Material material)
	{
		if ((bool)material.shader && (material.shader.name == "Sprites/Default-ColorFlash" || material.shader.name == "Sprites/Default"))
		{
			return material.HasProperty("_MainTex");
		}
		return false;
	}

	private void LoadShader()
	{
		if (attempted)
		{
			return;
		}
		attempted = true;
		AssetBundle assetBundle = null;
		try
		{
			string text;
			if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				text = "windows";
			}
			else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
			{
				text = "linux";
			}
			else
			{
				text = (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "mac" : "");
			}
			if (text.Length == 0)
			{
				throw new NotSupportedException("Plataforma sin shader de tela.");
			}
			using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SilksongLocal8.Cloth." + text) ?? throw new FileNotFoundException("Falta el shader de tela.");
			byte[] array = new byte[stream.Length];
			int num;
			for (int i = 0; i < array.Length; i += num)
			{
				num = stream.Read(array, i, array.Length - i);
				if (num == 0)
				{
					throw new EndOfStreamException();
				}
			}
			assetBundle = AssetBundle.LoadFromMemory(array);
			if (!assetBundle)
			{
				throw new InvalidDataException("No se pudo cargar el shader de tela.");
			}
			Shader[] array2 = assetBundle.LoadAllAssets<Shader>();
			foreach (Shader shader in array2)
			{
				if ((bool)shader && shader.name == "Local8/SilkCloth")
				{
					this.shader = shader;
					ownsShader = true;
					break;
				}
			}
			if (!this.shader || !this.shader.isSupported)
			{
				throw new NotSupportedException("El dispositivo gráfico no admite el shader de tela.");
			}
			string[] array3 = new string[7] { "_FlashAmount", "_FlashColor", "_CloakMaskTex", "_TargetHue", "_TargetSat", "_TargetVal", "_Strength" };
			foreach (string text2 in array3)
			{
				if (this.shader.FindPropertyIndex(text2) < 0)
				{
					throw new InvalidDataException("Contrato del shader de tela incompleto: " + text2);
				}
			}
			this.shader.hideFlags = HideFlags.HideAndDontSave;
		}
		catch (Exception ex)
		{
			LastError = "Tela: " + ex.GetBaseException().Message;
			if (ownsShader && (bool)this.shader)
			{
				UnityEngine.Object.Destroy(this.shader);
			}
			this.shader = null;
			ownsShader = false;
		}
		finally
		{
			if ((bool)assetBundle)
			{
				assetBundle.Unload(unloadAllLoadedObjects: false);
			}
		}
	}

	internal void Tick()
	{
		if (disposed)
		{
			return;
		}
		if (!installed)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
			installed = true;
		}
		if (Time.unscaledTime >= nextDiscovery)
		{
			nextDiscovery = Time.unscaledTime + 0.1f;
			PlayerSlot playerSlot = s.Slots[discovery++ % 8];
			if (s.IsCurrent(playerSlot) && (bool)playerSlot.Hero)
			{
				Register(playerSlot);
				Actor actor = actors[playerSlot.Index];
				if (actor != null)
				{
					for (int num = actor.Bindings.Count - 1; num >= 0; num--)
					{
						if (!Owned(actor.Bindings[num], actor))
						{
							Restore(actor.Bindings[num]);
							actor.Bindings.RemoveAt(num);
						}
					}
					actor.Roots.RemoveWhere((GameObject r) => !r);
					actor.DiscoveryRoots.RemoveAll((GameObject r) => !r);
					if (actor.DiscoveryRoots.Count > 1)
					{
						int num2 = actor.DiscoveryRoot % actor.DiscoveryRoots.Count;
						actor.DiscoveryRoot = (num2 + 1) % actor.DiscoveryRoots.Count;
						GameObject gameObject = actor.DiscoveryRoots[num2];
						if ((object)gameObject != playerSlot.Hero.gameObject && gameObject.activeInHierarchy)
						{
							Discover(actor, gameObject, playerSlot);
						}
					}
					Prune(actor);
				}
			}
		}
		if (!s.Settings.TintPlayers.Value)
		{
			if (!Revealing())
			{
				RestoreAll();
			}
			return;
		}
		LoadShader();
		if (!shader || lastPump == Time.frameCount)
		{
			return;
		}
		lastPump = Time.frameCount;
		liveMasks.Tick(Time.unscaledTime);
		int num3 = -1;
		for (int num4 = 0; num4 < requested.Length; num4++)
		{
			if (requested[num4] && !masks[num4] && !maskFailed[num4])
			{
				num3 = num4;
				break;
			}
		}
		if (num3 < 0)
		{
			return;
		}
		Texture2D texture2D = null;
		try
		{
			using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SilksongLocal8.Cloth.Mask" + num3) ?? throw new FileNotFoundException("Falta una máscara de tela.");
			ClothMaskData clothMaskData = ClothMaskData.Read(stream);
			bool flag = clothMaskData.IsBc4 && SystemInfo.SupportsTextureFormat(TextureFormat.BC4);
			if (!flag && !SystemInfo.SupportsTextureFormat(TextureFormat.R8))
			{
				throw new NotSupportedException("El dispositivo no admite las máscaras de tela.");
			}
			texture2D = new Texture2D(clothMaskData.Width, clothMaskData.Height, flag ? TextureFormat.BC4 : TextureFormat.R8, mipChain: false, linear: true)
			{
				name = "Local8.Cloth.Mask" + num3,
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			texture2D.LoadRawTextureData(flag ? clothMaskData.Blocks : clothMaskData.Expand());
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			masks[num3] = texture2D;
			texture2D = null;
		}
		catch (Exception ex)
		{
			maskFailed[num3] = true;
			LastError = "Tela: " + ex.GetBaseException().Message;
		}
		finally
		{
			if ((bool)texture2D)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
		}
	}

	private void BeforeCamera(Camera camera)
	{
		if (!camera || !s.Bound)
		{
			return;
		}
		int frameCount = Time.frameCount;
		GameCameras silentInstance = GameCameras.SilentInstance;
		bool flag = (bool)silentInstance && camera == silentInstance.mainCamera;
		if ((flag ? lastMainDraw : lastDraw) != frameCount)
		{
			lastDraw = frameCount;
			if (flag)
			{
				lastMainDraw = frameCount;
			}
			Draw();
		}
	}

	internal void Draw()
	{
		if (disposed || !s.Bound)
		{
			return;
		}
		if (!s.Settings.TintPlayers.Value && !Revealing())
		{
			RestoreAll();
			return;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot playerSlot in slots)
		{
			Actor actor = actors[playerSlot.Index];
			if (actor == null)
			{
				continue;
			}
			if (!s.IsCurrent(playerSlot) || actor.Handle != playerSlot.Handle)
			{
				Retire(playerSlot);
				continue;
			}
			RgbValue rgbValue = s.Settings.ColorValue(playerSlot.Index, cloth: true);
			ClothColor intent = new ClothColor((float)(int)rgbValue.R / 255f, (float)(int)rgbValue.G / 255f, (float)(int)rgbValue.B / 255f);
			float num = s.Settings.ClothStrength(playerSlot.Index);
			foreach (Binding binding in actor.Bindings)
			{
				if (!Owned(binding, actor))
				{
					Restore(binding);
					binding.State = "ownership changed";
					continue;
				}
				binding.NativePreference = !s.Settings.TintPlayers.Value || s.Settings.OriginalCloth(playerSlot.Index) || num <= 0f;
				if (!binding.NativePreference && (!binding.Renderer.enabled || !binding.Renderer.gameObject.activeInHierarchy))
				{
					continue;
				}
				binding.NativeKeywords = !binding.Attack && binding.Sprite is tk2dSprite tk2dSprite2 && (bool)tk2dSprite2 && tk2dSprite2.HasKeywordsDefined && RequiresNativeVariant(SpriteKeywords.Get(tk2dSprite2), binding.Body || binding.EventBody);
				binding.Color = rgbValue.Packed;
				binding.Intent = intent;
				binding.Strength = num;
				try
				{
					binding.State = (binding.Materials.Draw() ? "tracked" : "material state changed");
					for (int j = 0; j < Math.Min(binding.Slots.Count, binding.MaterialCount); j++)
					{
						RecordGap(actor, binding, binding.Slots[j], j);
					}
				}
				catch (Exception ex)
				{
					LastError = "Tela P" + (playerSlot.Index + 1) + ": " + ex.GetBaseException().Message;
					binding.State = "error";
				}
			}
		}
	}

	private Material? Apply(Actor actor, Binding binding, MaterialState slot, Material? source, int color, ClothColor intent, float strength)
	{
		if (!source)
		{
			slot.State = "missing material";
			return source;
		}
		if (!binding.Attack && !Native(source))
		{
			slot.State = "unhandled shader";
			return source;
		}
		Texture texture = Atlas(binding.Renderer, source);
		string collection = (((bool)binding.Sprite && (bool)binding.Sprite.Collection) ? binding.Sprite.Collection.name : "Texture2D");
		string spriteName = SpriteName(binding.Renderer, binding.Sprite);
		if (binding.Attack)
		{
			slot.Mask = -2;
			return ApplyAttack(actor, slot, source, texture, color, strength);
		}
		int num = (slot.Mask = (texture ? ClothColor.Mask(collection, texture.name, texture.width, texture.height, spriteName, source.name) : (-1)));
		if (!shader)
		{
			slot.State = "cloth shader unavailable";
			return source;
		}
		Texture2D texture2D;
		if (num >= 0)
		{
			requested[num] = true;
			texture2D = masks[num];
			if (!texture2D)
			{
				slot.State = (maskFailed[num] ? "mask failed" : "loading mask");
				return source;
			}
		}
		else
		{
			if ((!binding.Body && !binding.EventBody) || !(texture is Texture2D texture2D2) || !texture2D2)
			{
				slot.State = "no reviewed mask";
				return source;
			}
			texture2D = liveMasks.Request(texture2D2, out string state);
			if (!texture2D)
			{
				slot.State = state;
				return source;
			}
			num = (slot.Mask = -4);
		}
		OwnedMaterial ownedMaterial = null;
		foreach (OwnedMaterial material in actor.Materials)
		{
			if ((object)material.Source == source && (object)material.SourceAtlas == texture && (object)material.SourceShader == source.shader && material.Mask == num)
			{
				ownedMaterial = material;
				break;
			}
		}
		if (ownedMaterial == null)
		{
			if (actor.Materials.Count >= 256)
			{
				slot.State = "material budget";
				LastError = "Tela: límite de materiales personales.";
				return source;
			}
			ownedMaterial = new OwnedMaterial
			{
				Source = source,
				SourceAtlas = texture,
				SourceShader = source.shader,
				Mask = num,
				Material = new Material(source)
				{
					name = "Local8.Cloth · " + source.name,
					hideFlags = HideFlags.HideAndDontSave
				}
			};
			actor.Materials.Add(ownedMaterial);
		}
		if (ownedMaterial.Frame != Time.frameCount || ownedMaterial.Color != color || ownedMaterial.Strength != strength)
		{
			ownedMaterial.Material.CopyPropertiesFromMaterial(source);
			ownedMaterial.Material.shader = shader;
			ownedMaterial.Material.SetTexture(Properties.Mask, texture2D);
			ownedMaterial.Material.SetFloat(Properties.Strength, strength);
			SetColor(ownedMaterial.Material, intent);
			ownedMaterial.Frame = Time.frameCount;
			ownedMaterial.Color = color;
			ownedMaterial.Strength = strength;
		}
		slot.State = ((num == -4) ? "tinted with generated mask" : "tinted");
		return ownedMaterial.Material;
	}

	private Material ApplyAttack(Actor actor, MaterialState slot, Material source, Texture? atlas, int color, float strength)
	{
		string text = AttackProperty(source.HasProperty("_Color"), source.HasProperty("_TintColor"));
		if (text == null)
		{
			slot.State = "attack shader unavailable";
			return source;
		}
		OwnedMaterial ownedMaterial = null;
		foreach (OwnedMaterial material in actor.Materials)
		{
			if (material.Mask == -2 && (object)material.Source == source && (object)material.SourceAtlas == atlas && (object)material.SourceShader == source.shader)
			{
				ownedMaterial = material;
				break;
			}
		}
		if (ownedMaterial == null)
		{
			if (actor.Materials.Count >= 256)
			{
				slot.State = "material budget";
				return source;
			}
			ownedMaterial = new OwnedMaterial
			{
				Source = source,
				SourceAtlas = atlas,
				SourceShader = source.shader,
				Mask = -2,
				Material = new Material(source)
				{
					name = "Local8.Attack · " + source.name,
					hideFlags = HideFlags.HideAndDontSave
				}
			};
			actor.Materials.Add(ownedMaterial);
		}
		if (ownedMaterial.Frame != Time.frameCount || ownedMaterial.Color != color || ownedMaterial.Strength != strength)
		{
			ownedMaterial.Material.CopyPropertiesFromMaterial(source);
			Color value = AttackColor(source.GetColor(text), color, strength);
			ownedMaterial.Material.SetColor(text, value);
			ownedMaterial.Frame = Time.frameCount;
			ownedMaterial.Color = color;
			ownedMaterial.Strength = strength;
		}
		slot.State = "attack tinted";
		return ownedMaterial.Material;
	}

	internal static string? AttackProperty(bool color, bool tintColor)
	{
		if (!color)
		{
			if (!tintColor)
			{
				return null;
			}
			return "_TintColor";
		}
		return "_Color";
	}

	private static string? SpriteName(Renderer renderer, tk2dBaseSprite? sprite)
	{
		if (!sprite)
		{
			if (!(renderer is SpriteRenderer spriteRenderer) || !spriteRenderer.sprite)
			{
				return null;
			}
			return spriteRenderer.sprite.name;
		}
		return sprite.GetCurrentSpriteDef()?.name;
	}

	private void RecordGap(Actor actor, Binding binding, MaterialState slot, int index)
	{
		string state = slot.State;
		if (state != null)
		{
			int length = state.Length;
			if (length <= 13)
			{
				if (length != 6)
				{
					if (length != 12)
					{
						if (length == 13)
						{
							char c = state[0];
							if (c != 'a')
							{
								if (c == 'r' && state == "rescue reveal")
								{
									goto IL_00d4;
								}
							}
							else if (state == "attack tinted")
							{
								goto IL_00d4;
							}
						}
					}
					else if (state == "loading mask")
					{
						goto IL_00d4;
					}
				}
				else if (state == "tinted")
				{
					goto IL_00d4;
				}
			}
			else if (length != 17)
			{
				if (length != 22)
				{
					if (length == 26 && state == "tinted with generated mask")
					{
						goto IL_00d4;
					}
				}
				else if (state == "waiting for cloak mask")
				{
					goto IL_00d4;
				}
			}
			else if (state == "native preference")
			{
				goto IL_00d4;
			}
		}
		bool flag = false;
		goto IL_00dc;
		IL_00dc:
		if (flag)
		{
			slot.LastGap = "";
			slot.LastGapSprite = null;
			return;
		}
		string text = SpriteName(binding.Renderer, binding.Sprite);
		if (slot.LastGap == slot.State && slot.LastGapSprite == text)
		{
			return;
		}
		slot.LastGap = slot.State;
		slot.LastGapSprite = text;
		Material source = slot.Source;
		string text2 = (((bool)binding.Sprite && (bool)binding.Sprite.Collection) ? binding.Sprite.Collection.name : "Texture2D") + "/" + text + "/material" + index + "/" + (((bool)source && (bool)source.shader) ? source.shader.name : "");
		actor.Gaps.TryGetValue(text2, out string value);
		if (actor.Gaps.Count < 128 || value != null)
		{
			actor.Gaps[text2] = slot.State;
		}
		else
		{
			actor.GapsTruncated = true;
		}
		if (!(value == slot.State) && !actor.GapsTruncated && (binding.Body || binding.EventBody))
		{
			GameplayTrace? trace = s.Trace;
			if (trace != null && trace.Enabled)
			{
				Texture texture = (source ? Atlas(binding.Renderer, source) : null);
				string text3 = (texture ? $"{texture.name} {texture.width}x{texture.height}" : "?");
				s.Trace.RecordLimited("appearance-gap", actor.Handle.Slot + 1, text2, slot.State + " sprite=" + text2 + " texture=" + text3 + " object=" + binding.Renderer.name + ((binding.NativeKeywords && binding.Sprite is tk2dSprite instance) ? (" keywords=" + string.Join(",", SpriteKeywords.Get(instance) ?? new List<string>())) : ""));
			}
		}
		return;
		IL_00d4:
		flag = true;
		goto IL_00dc;
	}

	internal static Color AttackColor(Color native, int packed, float strength)
	{
		float t = ((float.IsNaN(strength) || float.IsInfinity(strength)) ? 0f : Mathf.Clamp01(strength));
		return new Color(native.r * Mathf.Lerp(1f, (float)((packed >> 16) & 0xFF) / 255f, t), native.g * Mathf.Lerp(1f, (float)((packed >> 8) & 0xFF) / 255f, t), native.b * Mathf.Lerp(1f, (float)(packed & 0xFF) / 255f, t), native.a);
	}

	private static void SetColor(Material material, ClothColor color)
	{
		material.SetFloat(Properties.Hue, color.Hue);
		material.SetFloat(Properties.Saturation, color.Saturation);
		material.SetFloat(Properties.Value, color.Value);
	}

	private static Texture? Atlas(Renderer renderer, Material source)
	{
		if (!(renderer is SpriteRenderer spriteRenderer) || !spriteRenderer.sprite)
		{
			if (!source.HasProperty("_MainTex"))
			{
				return null;
			}
			return source.mainTexture;
		}
		return spriteRenderer.sprite.texture;
	}

	private static void Restore(Binding binding)
	{
		binding.Materials.Restore();
		binding.State = "restored";
	}

	private void RestoreAll()
	{
		Actor[] array = actors;
		foreach (Actor actor in array)
		{
			if (actor == null)
			{
				continue;
			}
			foreach (Binding binding in actor.Bindings)
			{
				Restore(binding);
			}
		}
	}

	internal void Retire(PlayerSlot player)
	{
		Actor actor = actors[player.Index];
		if (actor == null)
		{
			return;
		}
		foreach (Binding binding in actor.Bindings)
		{
			Restore(binding);
		}
		actors[player.Index] = null;
		foreach (OwnedMaterial material in actor.Materials)
		{
			if ((bool)material.Material)
			{
				UnityEngine.Object.Destroy(material.Material);
			}
		}
		actor.Materials.Clear();
		actor.UsedMaterials.Clear();
		actor.Bindings.Clear();
		actor.Roots.Clear();
		actor.DiscoveryRoots.Clear();
	}

	internal void Reset()
	{
		if (installed)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
			installed = false;
		}
		PlayerSlot[] slots = s.Slots;
		foreach (PlayerSlot player in slots)
		{
			Retire(player);
		}
		Texture2D[] array = masks;
		foreach (Texture2D texture2D in array)
		{
			if ((object)texture2D != null && (bool)texture2D)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
		}
		Array.Clear(masks, 0, masks.Length);
		Array.Clear(maskFailed, 0, maskFailed.Length);
		Array.Clear(requested, 0, requested.Length);
		if (ownsShader && (bool)shader)
		{
			UnityEngine.Object.Destroy(shader);
		}
		shader = null;
		attempted = (ownsShader = false);
		liveMasks.Reset();
		preparedClips.Clear();
		lastPump = (lastDraw = (lastMainDraw = -1));
		discovery = 0;
		nextDiscovery = 0f;
		LastError = "";
	}

	internal object Snapshot()
	{
		int num = 0;
		int num2 = 0;
		List<object> list = new List<object>();
		Texture2D[] array = masks;
		foreach (Texture2D texture2D in array)
		{
			if ((object)texture2D != null && (bool)texture2D)
			{
				num++;
			}
		}
		for (int j = 0; j < actors.Length; j++)
		{
			Actor actor = actors[j];
			if (actor == null)
			{
				continue;
			}
			num2 += actor.Materials.Count;
			List<object> list2 = new List<object>();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			int num3 = 0;
			int num4 = 0;
			int num5 = 0;
			foreach (Binding binding in actor.Bindings)
			{
				if (!binding.Renderer)
				{
					continue;
				}
				bool flag = false;
				num4 += binding.MaterialCount;
				for (int k = 0; k < Math.Min(binding.Slots.Count, binding.MaterialCount); k++)
				{
					MaterialState materialState = binding.Slots[k];
					string text = ((binding.State == "tracked") ? materialState.State : binding.State);
					bool flag2;
					switch (text)
					{
					case "tinted":
					case "tinted with generated mask":
					case "attack tinted":
						flag2 = true;
						break;
					default:
						flag2 = false;
						break;
					}
					if (flag2)
					{
						flag = true;
						num5++;
					}
					Material source = materialState.Source;
					Texture texture = (source ? Atlas(binding.Renderer, source) : null);
					string text2 = (((bool)binding.Sprite && (bool)binding.Sprite.Collection) ? binding.Sprite.Collection.name : "Texture2D");
					string text3 = (texture ? texture.name : "");
					string text4 = (((bool)source && (bool)source.shader) ? source.shader.name : "");
					string text5;
					if ((bool)binding.Sprite)
					{
						text5 = binding.Sprite.GetCurrentSpriteDef()?.name ?? "";
					}
					else
					{
						text5 = ((binding.Renderer is SpriteRenderer spriteRenderer && (bool)spriteRenderer.sprite) ? spriteRenderer.sprite.name : "");
					}
					string item = text2 + "/" + text3 + "/" + text5 + "/" + text4 + "/material" + k + "/" + text;
					if (list2.Count < 96 && hashSet.Add(item))
					{
						list2.Add(new
						{
							collection = text2,
							texture = text3,
							sprite = text5,
							renderer = binding.Renderer.GetType().Name,
							objectName = binding.Renderer.name,
							width = (texture ? texture.width : 0),
							height = (texture ? texture.height : 0),
							sourceShader = text4,
							materialSlot = k,
							materialCount = binding.MaterialCount,
							mask = materialState.Mask,
							state = text,
							body = binding.Body,
							eventBody = binding.EventBody,
							attack = binding.Attack,
							active = binding.Renderer.gameObject.activeInHierarchy
						});
					}
				}
				if (flag)
				{
					num3++;
				}
			}
			list.Add(new
			{
				player = j + 1,
				cloth = s.Settings.ColorValue(j, cloth: true).Hex,
				accent = s.Settings.ColorValue(j).Hex,
				linked = s.Settings.Linked(j),
				original = s.Settings.OriginalCloth(j),
				strength = s.Settings.ClothStrength(j),
				coverageExhaustive = false,
				observedGaps = actor.Gaps,
				gapHistoryTruncated = actor.GapsTruncated,
				tracked = actor.Bindings.Count,
				tinted = num3,
				materialSlots = num4,
				tintedMaterialSlots = num5,
				coverage = list2
			});
		}
		return new
		{
			enabled = s.Settings.TintPlayers.Value,
			shaderReady = ((object)shader != null && (bool)shader),
			availableMasks = 27,
			sharedMasks = num,
			materials = num2,
			players = list,
			error = LastError
		};
	}

	public void Dispose()
	{
		if (!disposed)
		{
			Reset();
			disposed = true;
		}
	}
}
