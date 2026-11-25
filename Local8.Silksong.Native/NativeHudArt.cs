using System;
using System.Collections.Generic;
using System.Reflection;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NativeHudArt : IDisposable
{
	private sealed class PresentationBackend : HudRenderBackend
	{
		private readonly NativeHudArt owner;

		private readonly List<Renderer> renderers = new List<Renderer>(128);

		private readonly List<CanvasRenderer> canvas = new List<CanvasRenderer>(64);

		internal override bool Eligible
		{
			get
			{
				if (owner.presentation)
				{
					return owner.Visible;
				}
				return false;
			}
		}

		internal PresentationBackend(NativeHudArt owner)
		{
			this.owner = owner;
		}

		internal override bool Target(object camera)
		{
			GameCameras silentInstance = GameCameras.SilentInstance;
			if ((bool)silentInstance)
			{
				if (camera != silentInstance.hudCamera)
				{
					return camera == silentInstance.mainCamera;
				}
				return true;
			}
			return false;
		}

		internal override void Collect(List<object> targets)
		{
			GameCameras silentInstance = GameCameras.SilentInstance;
			if (!silentInstance || !silentInstance.hudCanvasSlideOut || !owner.root || (object)owner.root != silentInstance.hudCanvasSlideOut.transform)
			{
				return;
			}
			foreach (Transform tree in owner.trees)
			{
				if (!tree || tree == owner.root || !tree.IsChildOf(owner.root))
				{
					continue;
				}
				renderers.Clear();
				tree.GetComponentsInChildren(includeInactive: true, renderers);
				foreach (Renderer renderer in renderers)
				{
					if ((bool)renderer)
					{
						targets.Add(renderer);
					}
				}
				canvas.Clear();
				tree.GetComponentsInChildren(includeInactive: true, canvas);
				foreach (CanvasRenderer canva in canvas)
				{
					if ((bool)canva)
					{
						targets.Add(canva);
					}
				}
			}
		}

		internal override bool Alive(object target)
		{
			if (target is UnityEngine.Object obj)
			{
				return obj;
			}
			return false;
		}

		internal override bool Hidden(object target)
		{
			if (!(target is Renderer renderer))
			{
				return ((CanvasRenderer)target).cull;
			}
			return renderer.forceRenderingOff;
		}

		internal override void Hide(object target, bool hidden)
		{
			if (target is Renderer renderer)
			{
				renderer.forceRenderingOff = hidden;
			}
			else
			{
				((CanvasRenderer)target).cull = hidden;
			}
		}
	}

	internal sealed class Image
	{
		internal Texture2D? Texture;

		internal string Error = "";

		internal bool Complete;

		internal readonly UnityEngine.Object? Source;

		internal readonly tk2dSpriteDefinition? Definition;

		internal Image(Sprite sprite)
		{
			Source = sprite;
		}

		internal Image(tk2dSpriteDefinition definition)
		{
			Definition = definition;
		}
	}

	private readonly List<Transform> trees = new List<Transform>(64);

	private static readonly FieldInfo[] ToolVisuals = VisualFields(typeof(RadialHudIcon), "icon", "radialImage", "radialImageBg");

	private static readonly FieldInfo[] ToolExtraVisuals = VisualFields(typeof(ToolHudIcon), "skillZapIcon");

	private static readonly FieldInfo[] FrameVisuals = VisualFields(typeof(BindOrbHudFrame), "changeParticle", "hunterV2Bar", "hunterV3BarA", "hunterV3BarB", "hunterV3ExtraHitEffect", "reaperModeEffect");

	private static readonly FieldInfo MeterVisuals = FieldAccess.Field(typeof(BindOrbHudFrame), "warriorMeterAnims");

	private static readonly FieldInfo MeterEffects = FieldAccess.Field(typeof(BindOrbHudFrame).GetNestedType("MeterAnims", BindingFlags.Public | BindingFlags.NonPublic), "IncreaseEffects");

	private readonly LocalSession s;

	private readonly Dictionary<object, Image> images = new Dictionary<object, Image>(ReferenceComparer<object>.Instance);

	private readonly Queue<Image> pending = new Queue<Image>();

	private readonly HudRenderLease rendering;

	private readonly Dictionary<string, Image?> frames = new Dictionary<string, Image>(StringComparer.Ordinal);

	private Transform? root;

	private BindOrbHudFrame? frame;

	private tk2dSpriteAnimator? frameAnimator;

	private float discoverAt;

	private int lastPump = -1;

	private bool installed;

	private bool presentation;

	private bool disposed;

	internal Image? Full;

	internal Image? Empty;

	internal Image? Blue;

	internal string LastError = "";

	private string healthSource = "";

	private int copied;

	private static readonly FieldInfo SpoolParent = FieldAccess.Field(typeof(SilkSpool), "spoolParent");

	private static readonly FieldInfo BindOrb = FieldAccess.Field(typeof(SilkSpool), "bindOrb");

	private static readonly FieldInfo ActiveSpool = FieldAccess.Field(typeof(SilkSpool), "activeParent");

	private static readonly FieldInfo BrokenSpool = FieldAccess.Field(typeof(SilkSpool), "brokenParent");

	private static readonly FieldInfo CursedSpool = FieldAccess.Field(typeof(SilkSpool), "cursedParent");

	private static readonly FieldInfo DrawnSpool = FieldAccess.Field(typeof(SilkSpool), "hasDrawnSpool");

	private readonly SilkHudRefresh silkRefresh = new SilkHudRefresh();

	private SilkSpool? observedSpool;

	private int silkRedraws;

	private int silkExpected;

	private int silkNativeParents;

	private static readonly Dictionary<string, FieldInfo> FrameFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);

	internal bool Visible
	{
		get
		{
			if (!CanPresent || !s.Settings.ShowHud.Value)
			{
				return false;
			}
			for (int i = 1; i < s.Slots.Length; i++)
			{
				if (s.Slots[i].Requested)
				{
					return true;
				}
			}
			return false;
		}
	}

	internal bool CanPresent
	{
		get
		{
			if (disposed || !s.Bound || s.PanelOpen || !s.PresentationAllowed || s.Compatibility.BlocksInput)
			{
				return false;
			}
			GameCameras silentInstance = GameCameras.SilentInstance;
			if ((bool)silentInstance && !silentInstance.IsInCinematic && HudCanvas.IsVisible && !HudGlobalHide.IsHidden)
			{
				return ScreenFaderState.Alpha < 0.5f;
			}
			return false;
		}
	}

	private static FieldInfo[] VisualFields(Type type, params string[] names)
	{
		FieldInfo[] array = new FieldInfo[names.Length];
		for (int i = 0; i < names.Length; i++)
		{
			array[i] = FieldAccess.Field(type, names[i]);
		}
		return array;
	}

	private void AddTree(Transform tree)
	{
		if (!root || !tree || tree == root || !tree.IsChildOf(root))
		{
			return;
		}
		for (int i = 0; i < trees.Count; i++)
		{
			if ((bool)trees[i] && ((object)trees[i] == tree || tree.IsChildOf(trees[i])))
			{
				return;
			}
		}
		for (int num = trees.Count - 1; num >= 0; num--)
		{
			if (!trees[num] || trees[num].IsChildOf(tree))
			{
				trees.RemoveAt(num);
			}
		}
		trees.Add(tree);
	}

	private void AddVisual(object? source)
	{
		if (source is GameObject gameObject && (bool)gameObject)
		{
			AddTree(gameObject.transform);
		}
		else if (source is Component component && (bool)component)
		{
			AddTree(component.transform);
		}
	}

	private void AddVisuals(object source, FieldInfo[] fields)
	{
		foreach (FieldInfo fieldInfo in fields)
		{
			AddVisual(fieldInfo.GetValue(source));
		}
	}

	private void AddFrame(BindOrbHudFrame source)
	{
		AddTree(source.transform);
		AddVisuals(source, FrameVisuals);
		if (!(MeterVisuals.GetValue(source) is Array array))
		{
			return;
		}
		foreach (object item in array)
		{
			if (item != null && MeterEffects.GetValue(item) is GameObject[] array2)
			{
				GameObject[] array3 = array2;
				foreach (GameObject source2 in array3)
				{
					AddVisual(source2);
				}
			}
		}
	}

	private void BeforeCamera(Camera camera)
	{
		Present(camera);
	}

	private void BeforeCanvas()
	{
		Present(null);
	}

	private void Present(object? camera)
	{
		try
		{
			if (camera == null)
			{
				rendering.BeforeCanvas();
			}
			else
			{
				rendering.BeforeCamera(camera);
			}
		}
		catch (Exception ex)
		{
			presentation = false;
			LastError = "HUD rendering: " + ex.GetBaseException().Message;
			try
			{
				Restore();
			}
			catch (Exception ex2)
			{
				LastError = LastError + "; restore: " + ex2.GetBaseException().Message;
			}
		}
	}

	private void Restore()
	{
		rendering.Restore();
	}

	internal NativeHudArt(LocalSession session)
	{
		s = session;
		rendering = new HudRenderLease(new PresentationBackend(this));
	}

	internal void SetPresentation(bool ready)
	{
		presentation = ready;
		if (!ready)
		{
			Restore();
		}
	}

	internal void InvalidatePresentation()
	{
		SetPresentation(ready: false);
		discoverAt = 0f;
		silkRefresh.Reset();
	}

	internal void RefreshPrimarySilk(SilkHudMode mode)
	{
		GameCameras silentInstance = GameCameras.SilentInstance;
		SilkSpool silkSpool = (silentInstance ? silentInstance.silkSpool : null);
		if (!silkSpool)
		{
			silkRefresh.Reset();
			observedSpool = null;
			return;
		}
		if ((object)observedSpool != silkSpool)
		{
			observedSpool = silkSpool;
			silkRefresh.Reset();
		}
		try
		{
			GameObject gameObject = ActiveSpool.GetValue(silkSpool) as GameObject;
			GameObject gameObject2 = BrokenSpool.GetValue(silkSpool) as GameObject;
			GameObject gameObject3 = CursedSpool.GetValue(silkSpool) as GameObject;
			if (!gameObject || !gameObject2 || !gameObject3)
			{
				silkRefresh.Reset();
				return;
			}
			int activeParents = (int)((gameObject.activeSelf ? 1u : 0u) | (uint)(gameObject2.activeSelf ? 2 : 0)) | (gameObject3.activeSelf ? 4 : 0);
			silkExpected = (int)mode;
			silkNativeParents = activeParents;
			if (silkRefresh.Observe(mode, activeParents, (bool)DrawnSpool.GetValue(silkSpool), CanPresent))
			{
				silkSpool.DrawSpool();
				silkRedraws++;
				AddTree(gameObject.transform);
				AddTree(gameObject2.transform);
				AddTree(gameObject3.transform);
			}
		}
		catch (Exception ex)
		{
			silkRefresh.Reset();
			LastError = "P1 silk presentation: " + ex.GetBaseException().Message;
		}
	}

	internal Image? Request(Sprite? sprite)
	{
		if (!sprite || disposed)
		{
			return null;
		}
		if (images.TryGetValue(sprite, out Image value))
		{
			return value;
		}
		if (images.Count >= 192)
		{
			return null;
		}
		Image image = new Image(sprite);
		images.Add(sprite, image);
		pending.Enqueue(image);
		return image;
	}

	private Image? Request(tk2dSpriteDefinition? definition)
	{
		if (definition == null || disposed)
		{
			return null;
		}
		if (images.TryGetValue(definition, out Image value))
		{
			return value;
		}
		if (images.Count >= 192)
		{
			return null;
		}
		Image image = new Image(definition);
		images.Add(definition, image);
		pending.Enqueue(image);
		return image;
	}

	internal Image? CrestFrame(string crest)
	{
		if (frames.TryGetValue(crest, out Image value))
		{
			return value;
		}
		if (!frame || !frameAnimator || !frameAnimator.Library)
		{
			return null;
		}
		string text = crest switch
		{
			"Hunter_v2" => "hunterV2FrameAnims", 
			"Hunter_v3" => "hunterV3FrameAnims", 
			"Cloakless" => "cloaklessFrameAnims", 
			"Warrior" => "warriorFrameAnims", 
			"Reaper" => "reaperFrameAnims", 
			"Wanderer" => "wandererFrameAnims", 
			"Cursed" => "cursedV1FrameAnims", 
			"Witch" => "witchFrameAnims", 
			"Toolmaster" => "toolmasterFrameAnims", 
			"Spell" => "spellFrameAnims", 
			_ => "defaultFrameAnims", 
		};
		try
		{
			if (!FrameFields.TryGetValue(text, out FieldInfo value2))
			{
				value2 = FieldAccess.Field(typeof(BindOrbHudFrame), text);
				FrameFields.Add(text, value2);
			}
			object value3 = value2.GetValue(frame);
			string text2 = ((value3 == null) ? null : (FieldAccess.Field(value3.GetType(), "Idle").GetValue(value3) as string));
			Image image = (string.IsNullOrEmpty(text2) ? null : Request(Clip(frameAnimator, text2, contains: false)));
			frames[crest] = image;
			return image;
		}
		catch (Exception ex)
		{
			LastError = "Crest artwork: " + ex.GetBaseException().Message;
			frames[crest] = null;
			return null;
		}
	}

	internal void Tick()
	{
		if (disposed || !s.Bound)
		{
			return;
		}
		Restore();
		if (!installed)
		{
			Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
			Canvas.willRenderCanvases += BeforeCanvas;
			installed = true;
		}
		if (Time.unscaledTime >= discoverAt)
		{
			discoverAt = Time.unscaledTime + 2f;
			try
			{
				Discover();
			}
			catch (Exception ex)
			{
				LastError = "HUD discovery: " + ex.GetBaseException().Message;
			}
		}
		if (pending.Count == 0 || Time.frameCount == lastPump || Time.frameCount % 2 != 0)
		{
			return;
		}
		lastPump = Time.frameCount;
		Image image = pending.Dequeue();
		try
		{
			image.Texture = Extract(image);
			if ((bool)image.Texture)
			{
				copied++;
			}
		}
		catch (Exception ex2)
		{
			image.Error = ex2.GetBaseException().Message;
			LastError = "HUD artwork: " + image.Error;
		}
		finally
		{
			image.Complete = true;
		}
	}

	private void Discover()
	{
		GameCameras silentInstance = GameCameras.SilentInstance;
		if (!silentInstance || !silentInstance.hudCanvasSlideOut)
		{
			return;
		}
		Transform transform = silentInstance.hudCanvasSlideOut.transform;
		if (root != transform)
		{
			Restore();
			trees.Clear();
			root = transform;
			Full = (Empty = (Blue = null));
			frame = null;
			frameAnimator = null;
			frames.Clear();
			healthSource = "";
		}
		Restore();
		trees.Clear();
		tk2dBaseSprite[] componentsInChildren = root.GetComponentsInChildren<tk2dBaseSprite>(includeInactive: true);
		foreach (tk2dBaseSprite tk2dBaseSprite2 in componentsInChildren)
		{
			if (!tk2dBaseSprite2)
			{
				continue;
			}
			string text = tk2dBaseSprite2.name.ToLowerInvariant();
			bool flag = text == "health" || text.StartsWith("health ", StringComparison.Ordinal) || text.StartsWith("health_", StringComparison.Ordinal);
			bool flag2 = tk2dBaseSprite2.GetComponentInParent<BlueHealth>();
			if (flag || flag2)
			{
				AddTree(tk2dBaseSprite2.transform);
				tk2dSpriteAnimator component = tk2dBaseSprite2.GetComponent<tk2dSpriteAnimator>();
				if (flag && Full == null)
				{
					Full = Request(Clip(component, "Idle", contains: true) ?? tk2dBaseSprite2.GetCurrentSpriteDef());
					Empty = Request(Clip(component, "empty", contains: true));
					healthSource = tk2dBaseSprite2.name;
				}
				if (flag2 && Blue == null)
				{
					Blue = Request(Clip(component, "Idle", contains: true) ?? tk2dBaseSprite2.GetCurrentSpriteDef());
				}
			}
		}
		SilkSpool silkSpool = silentInstance.silkSpool;
		if ((bool)silkSpool)
		{
			AddTree(silkSpool.transform);
			GameObject gameObject = SpoolParent.GetValue(silkSpool) as GameObject;
			if ((bool)gameObject)
			{
				AddTree(gameObject.transform);
			}
			FieldInfo[] array = new FieldInfo[3] { ActiveSpool, BrokenSpool, CursedSpool };
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i].GetValue(silkSpool) is GameObject gameObject2 && (bool)gameObject2)
				{
					AddTree(gameObject2.transform);
				}
			}
			PlayMakerFSM playMakerFSM = BindOrb.GetValue(silkSpool) as PlayMakerFSM;
			if ((bool)playMakerFSM)
			{
				AddTree(playMakerFSM.transform);
			}
		}
		frame = root.GetComponentInChildren<BindOrbHudFrame>(includeInactive: true);
		if ((bool)frame)
		{
			frameAnimator = frame.GetComponent<tk2dSpriteAnimator>();
		}
		BindOrbHudFrame[] componentsInChildren2 = root.GetComponentsInChildren<BindOrbHudFrame>(includeInactive: true);
		foreach (BindOrbHudFrame bindOrbHudFrame in componentsInChildren2)
		{
			if ((bool)bindOrbHudFrame)
			{
				AddFrame(bindOrbHudFrame);
			}
		}
		ToolHudIcon[] componentsInChildren3 = root.GetComponentsInChildren<ToolHudIcon>(includeInactive: true);
		foreach (ToolHudIcon toolHudIcon in componentsInChildren3)
		{
			if ((bool)toolHudIcon)
			{
				AddTree(toolHudIcon.transform);
				AddVisuals(toolHudIcon, ToolVisuals);
				AddVisuals(toolHudIcon, ToolExtraVisuals);
			}
		}
		HealthSpecialHealIndicator[] componentsInChildren4 = root.GetComponentsInChildren<HealthSpecialHealIndicator>(includeInactive: true);
		foreach (HealthSpecialHealIndicator healthSpecialHealIndicator in componentsInChildren4)
		{
			if ((bool)healthSpecialHealIndicator)
			{
				AddTree(healthSpecialHealIndicator.transform);
			}
		}
		BlueHealth[] componentsInChildren5 = root.GetComponentsInChildren<BlueHealth>(includeInactive: true);
		foreach (BlueHealth blueHealth in componentsInChildren5)
		{
			if ((bool)blueHealth)
			{
				AddTree(blueHealth.transform);
			}
		}
	}

	private static tk2dSpriteDefinition? Clip(tk2dSpriteAnimator? animator, string part, bool contains)
	{
		if (!animator || !animator.Library || animator.Library.clips == null)
		{
			return null;
		}
		tk2dSpriteAnimationClip tk2dSpriteAnimationClip2 = null;
		tk2dSpriteAnimationClip[] clips = animator.Library.clips;
		foreach (tk2dSpriteAnimationClip tk2dSpriteAnimationClip3 in clips)
		{
			if (tk2dSpriteAnimationClip3 != null && tk2dSpriteAnimationClip3.frames != null && tk2dSpriteAnimationClip3.frames.Length != 0)
			{
				if (string.Equals(tk2dSpriteAnimationClip3.name, part, StringComparison.OrdinalIgnoreCase))
				{
					tk2dSpriteAnimationClip2 = tk2dSpriteAnimationClip3;
					break;
				}
				if (contains && tk2dSpriteAnimationClip3.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0 && tk2dSpriteAnimationClip2 == null)
				{
					tk2dSpriteAnimationClip2 = tk2dSpriteAnimationClip3;
				}
			}
		}
		if (tk2dSpriteAnimationClip2 == null)
		{
			return null;
		}
		tk2dSpriteAnimationFrame tk2dSpriteAnimationFrame2 = tk2dSpriteAnimationClip2.frames[0];
		if (!tk2dSpriteAnimationFrame2.spriteCollection)
		{
			return null;
		}
		tk2dSpriteDefinition[] spriteDefinitions = tk2dSpriteAnimationFrame2.spriteCollection.inst.spriteDefinitions;
		if (tk2dSpriteAnimationFrame2.spriteId < 0 || tk2dSpriteAnimationFrame2.spriteId >= spriteDefinitions.Length)
		{
			return null;
		}
		return spriteDefinitions[tk2dSpriteAnimationFrame2.spriteId];
	}

	private static Texture2D? Extract(Image image)
	{
		Texture texture;
		Vector2[] array;
		Vector2[] array2;
		int[] array3;
		if (image.Source is Sprite sprite && (bool)sprite)
		{
			texture = sprite.texture;
			array = sprite.vertices;
			array2 = sprite.uv;
			ushort[] triangles = sprite.triangles;
			array3 = new int[triangles.Length];
			for (int i = 0; i < triangles.Length; i++)
			{
				array3[i] = triangles[i];
			}
		}
		else
		{
			tk2dSpriteDefinition definition = image.Definition;
			if (definition == null)
			{
				return null;
			}
			Material material = (definition.materialInst ? definition.materialInst : definition.material);
			texture = (material ? material.mainTexture : null);
			if (definition.positions == null || definition.uvs == null)
			{
				return null;
			}
			array = new Vector2[definition.positions.Length];
			for (int j = 0; j < array.Length; j++)
			{
				array[j] = definition.positions[j];
			}
			array2 = definition.uvs;
			array3 = definition.indices;
		}
		if (!texture || array.Length < 3 || array2.Length != array.Length || array3 == null || array3.Length < 3)
		{
			return null;
		}
		float num = float.MaxValue;
		float num2 = float.MaxValue;
		float num3 = float.MinValue;
		float num4 = float.MinValue;
		float num5 = 1f;
		float num6 = 1f;
		float num7 = 0f;
		float num8 = 0f;
		for (int k = 0; k < array.Length; k++)
		{
			num = Mathf.Min(num, array[k].x);
			num3 = Mathf.Max(num3, array[k].x);
			num2 = Mathf.Min(num2, array[k].y);
			num4 = Mathf.Max(num4, array[k].y);
			num5 = Mathf.Min(num5, array2[k].x);
			num7 = Mathf.Max(num7, array2[k].x);
			num6 = Mathf.Min(num6, array2[k].y);
			num8 = Mathf.Max(num8, array2[k].y);
		}
		if (num3 <= num || num4 <= num2 || num7 <= num5 || num8 <= num6)
		{
			return null;
		}
		int num9 = Mathf.Clamp(Mathf.CeilToInt((num7 - num5) * (float)texture.width), 2, 512);
		int num10 = Mathf.Clamp(Mathf.CeilToInt((num8 - num6) * (float)texture.height), 2, 512);
		float num11 = (num3 - num) / (num4 - num2);
		int num12 = ((num11 >= 1f) ? 128 : Mathf.Max(2, Mathf.RoundToInt(128f * num11)));
		int num13 = ((num11 >= 1f) ? Mathf.Max(2, Mathf.RoundToInt(128f / num11)) : 128);
		RenderTexture renderTexture = null;
		Texture2D texture2D = null;
		Texture2D texture2D2 = null;
		RenderTexture active = RenderTexture.active;
		try
		{
			renderTexture = RenderTexture.GetTemporary(num9, num10, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			Graphics.Blit(texture, renderTexture, new Vector2(num7 - num5, num8 - num6), new Vector2(num5, num6));
			RenderTexture.active = renderTexture;
			texture2D = new Texture2D(num9, num10, TextureFormat.RGBA32, mipChain: false);
			texture2D.ReadPixels(new Rect(0f, 0f, num9, num10), 0, 0, recalculateMipMaps: false);
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: false);
			Color32[] pixels = texture2D.GetPixels32();
			Color32[] array4 = new Color32[num12 * num13];
			for (int l = 0; l < num13; l++)
			{
				for (int m = 0; m < num12; m++)
				{
					double x = (double)num + ((double)m + 0.5) * (double)(num3 - num) / (double)num12;
					double y = (double)num2 + ((double)l + 0.5) * (double)(num4 - num2) / (double)num13;
					for (int n = 0; n + 2 < array3.Length; n += 3)
					{
						int num14 = array3[n];
						int num15 = array3[n + 1];
						int num16 = array3[n + 2];
						if (num14 >= 0 && num15 >= 0 && num16 >= 0 && num14 < array.Length && num15 < array.Length && num16 < array.Length && HudLayout.Barycentric(x, y, array[num14].x, array[num14].y, array[num15].x, array[num15].y, array[num16].x, array[num16].y, out var a, out var b, out var c))
						{
							double num17 = a * (double)array2[num14].x + b * (double)array2[num15].x + c * (double)array2[num16].x;
							double num18 = a * (double)array2[num14].y + b * (double)array2[num15].y + c * (double)array2[num16].y;
							int num19 = Mathf.Clamp((int)((num17 - (double)num5) / (double)(num7 - num5) * (double)num9), 0, num9 - 1);
							int num20 = Mathf.Clamp((int)((num18 - (double)num6) / (double)(num8 - num6) * (double)num10), 0, num10 - 1);
							array4[l * num12 + m] = pixels[num20 * num9 + num19];
							break;
						}
					}
				}
			}
			texture2D2 = new Texture2D(num12, num13, TextureFormat.RGBA32, mipChain: false)
			{
				name = "Local8.HudArtwork",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.HideAndDontSave
			};
			texture2D2.SetPixels32(array4);
			texture2D2.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			Texture2D result = texture2D2;
			texture2D2 = null;
			return result;
		}
		finally
		{
			RenderTexture.active = active;
			if ((bool)renderTexture)
			{
				RenderTexture.ReleaseTemporary(renderTexture);
			}
			if ((bool)texture2D)
			{
				UnityEngine.Object.Destroy(texture2D);
			}
			if ((bool)texture2D2)
			{
				UnityEngine.Object.Destroy(texture2D2);
			}
		}
	}

	internal object Snapshot()
	{
		return new
		{
			uniformPrimary = true,
			visible = (presentation && Visible),
			cachedArtwork = images.Count,
			readyArtwork = copied,
			queuedArtwork = pending.Count,
			nativePresentationTrees = trees.Count,
			renderLeases = rendering.Count,
			primarySilkRedraws = silkRedraws,
			primarySilkExpected = silkExpected,
			primarySilkParents = silkNativeParents,
			healthSource = healthSource,
			error = LastError
		};
	}

	internal void Reset()
	{
		presentation = false;
		try
		{
			Restore();
		}
		finally
		{
			if (installed)
			{
				Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
				Canvas.willRenderCanvases -= BeforeCanvas;
				installed = false;
			}
		}
		foreach (Image value in images.Values)
		{
			if ((bool)value.Texture)
			{
				UnityEngine.Object.Destroy(value.Texture);
			}
		}
		images.Clear();
		pending.Clear();
		frames.Clear();
		trees.Clear();
		root = null;
		Full = (Empty = (Blue = null));
		frame = null;
		frameAnimator = null;
		copied = 0;
		discoverAt = 0f;
		lastPump = -1;
		healthSource = "";
		LastError = "";
		observedSpool = null;
		silkRefresh.Reset();
		silkRedraws = (silkExpected = (silkNativeParents = 0));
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
