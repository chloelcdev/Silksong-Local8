using System;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal sealed class NativeRescueVisual : RescueVisual
{
	private readonly LocalSession s;

	private readonly PlayerSlot player;

	private readonly ActorPreparation identity;

	private GameObject? root;

	private tk2dSprite? sprite;

	private AudioSource? audio;

	private tk2dSpriteAnimationClip? clip;

	private float elapsed;

	private int frame = -1;

	private bool paused;

	private bool registered;

	private readonly string description;

	private static readonly FieldAccess.InstanceField<HeroAudioController, AudioSource?> SilkAudio = FieldAccess.Instance<HeroAudioController, AudioSource>("dashSilk");

	private static AudioClip? fallbackCloth;

	internal override string Source => description;

	internal NativeRescueVisual(LocalSession s, PlayerSlot p, Vector3 at)
	{
		this.s = s;
		player = p;
		identity = new ActorPreparation(s, p);
		try
		{
			tk2dSprite component = p.Hero.GetComponent<tk2dSprite>();
			if (!component || !component.Collection)
			{
				throw new InvalidOperationException("No está disponible el sprite nativo de esta Hornet.");
			}
			tk2dSpriteAnimator component2 = p.Hero.GetComponent<tk2dSpriteAnimator>();
			clip = FindClip(component2);
			root = new GameObject("Local8.SilkRescue.P" + (p.Index + 1));
			root.SetActive(value: false);
			root.layer = component.gameObject.layer;
			root.transform.position = at;
			root.transform.localScale = component.transform.lossyScale;
			sprite = root.AddComponent<tk2dSprite>();
			sprite.SetSprite(component.Collection, component.spriteId);
			sprite.FlipX = component.FlipX;
			sprite.color = component.color;
			Renderer component3 = sprite.GetComponent<Renderer>();
			Renderer component4 = component.GetComponent<Renderer>();
			if ((bool)component3 && (bool)component4)
			{
				component3.sortingLayerID = component4.sortingLayerID;
				component3.sortingOrder = component4.sortingOrder + 1;
			}
			identity.Require();
			s.BindPooled(root, p);
			registered = true;
			identity.Require();
			string text = PrepareActivation(p, component2);
			description = "animation=" + (clip?.name ?? "native body frame (bind loop unavailable)") + "; audio=" + text;
			s.ReportFlow("rescue", "native presentation " + description, p.Index + 1);
			identity.Require();
			UnityEngine.Object.DontDestroyOnLoad(root);
			root.SetActive(value: true);
			if ((bool)audio)
			{
				audio.Play();
			}
			Move(at, 0f, false);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	internal static bool BindName(string? name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		string[] array = name.Split(new char[3] { ' ', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
		foreach (string a in array)
		{
			if (string.Equals(a, "Bind", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "Binding", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	internal static int LoopScore(string? name)
	{
		if (!BindName(name))
		{
			return 0;
		}
		string[] array = name.Split(new char[3] { ' ', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
		bool flag = false;
		string[] array2 = array;
		for (int i = 0; i < array2.Length; i++)
		{
			if (string.Equals(array2[i], "Loop", StringComparison.OrdinalIgnoreCase))
			{
				flag = true;
			}
		}
		if (!flag)
		{
			return 0;
		}
		if (array.Length != 2)
		{
			return 1;
		}
		return 2;
	}

	internal static bool ClothName(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}
		string text = name.ToLowerInvariant();
		string[] array = new string[5] { "voice", "vocal", "grunt", "effort", "gasp" };
		foreach (string value in array)
		{
			if (text.Contains(value))
			{
				return false;
			}
		}
		array = new string[5] { "cloth", "silk", "thread", "weave", "bind" };
		foreach (string value2 in array)
		{
			if (text.Contains(value2))
			{
				return true;
			}
		}
		return false;
	}

	private static tk2dSpriteAnimationClip? FindClip(tk2dSpriteAnimator? animator)
	{
		if (!animator || !animator.Library || animator.Library.clips == null)
		{
			return null;
		}
		tk2dSpriteAnimationClip tk2dSpriteAnimationClip2 = null;
		int num = 0;
		bool flag = false;
		tk2dSpriteAnimationClip[] clips = animator.Library.clips;
		foreach (tk2dSpriteAnimationClip tk2dSpriteAnimationClip3 in clips)
		{
			bool flag2 = tk2dSpriteAnimationClip3 == null || tk2dSpriteAnimationClip3.frames == null || tk2dSpriteAnimationClip3.frames.Length == 0 || !PartyMath.Finite(tk2dSpriteAnimationClip3.fps) || tk2dSpriteAnimationClip3.fps <= 0f;
			if (!flag2)
			{
				tk2dSpriteAnimationClip.WrapMode wrapMode = tk2dSpriteAnimationClip3.wrapMode;
				bool flag3 = (uint)wrapMode <= 1u;
				flag2 = !flag3;
			}
			if (!flag2)
			{
				int num2 = LoopScore(tk2dSpriteAnimationClip3.name);
				if (num2 > num)
				{
					num = num2;
					tk2dSpriteAnimationClip2 = tk2dSpriteAnimationClip3;
					flag = false;
				}
				else if (num2 > 0 && num2 == num && tk2dSpriteAnimationClip3 != tk2dSpriteAnimationClip2)
				{
					flag = true;
				}
			}
		}
		if (!flag)
		{
			return tk2dSpriteAnimationClip2;
		}
		return null;
	}

	internal static int FrameAt(double seconds, float fps, int count, int loopStart)
	{
		if (!PartyMath.Finite(seconds) || !PartyMath.Finite(fps) || seconds < 0.0 || fps <= 0f || count <= 0)
		{
			return 0;
		}
		loopStart = Math.Max(0, Math.Min(count - 1, loopStart));
		double num = Math.Floor(seconds * (double)fps);
		if (!(num < (double)count))
		{
			return loopStart + (int)((num - (double)loopStart) % (double)(count - loopStart));
		}
		return (int)num;
	}

	internal override void Move(Vector3 position, float delta, bool pause)
	{
		if (!identity.Current || !root || !sprite)
		{
			return;
		}
		root.transform.position = position;
		if ((bool)audio && pause != paused)
		{
			if (pause)
			{
				audio.Pause();
			}
			else
			{
				audio.UnPause();
			}
		}
		paused = pause;
		if (pause || clip == null)
		{
			return;
		}
		if (PartyMath.Finite(delta) && delta > 0f)
		{
			elapsed += Mathf.Min(delta, 0.05f);
		}
		int num = FrameAt(elapsed, clip.fps, clip.frames.Length, (clip.wrapMode == tk2dSpriteAnimationClip.WrapMode.LoopSection) ? clip.loopStart : 0);
		if (num != frame)
		{
			frame = num;
			tk2dSpriteAnimationFrame tk2dSpriteAnimationFrame2 = clip.frames[num];
			if (tk2dSpriteAnimationFrame2 != null && (bool)tk2dSpriteAnimationFrame2.spriteCollection && tk2dSpriteAnimationFrame2.spriteId >= 0 && tk2dSpriteAnimationFrame2.spriteId < tk2dSpriteAnimationFrame2.spriteCollection.inst.spriteDefinitions.Length)
			{
				sprite.SetSprite(tk2dSpriteAnimationFrame2.spriteCollection, tk2dSpriteAnimationFrame2.spriteId);
				s.Appearance.FrameChanged(player, sprite);
			}
		}
	}

	private string PrepareActivation(PlayerSlot p, tk2dSpriteAnimator? animator)
	{
		AudioClip audioClip = null;
		AudioSource audioSource = null;
		float num = 1f;
		if ((bool)animator)
		{
			PlayMakerFSM[] componentsInChildren = p.Hero.GetComponentsInChildren<PlayMakerFSM>(includeInactive: true);
			foreach (PlayMakerFSM playMakerFSM in componentsInChildren)
			{
				if (!playMakerFSM || playMakerFSM.FsmStates == null)
				{
					continue;
				}
				FsmState[] fsmStates = playMakerFSM.FsmStates;
				foreach (FsmState fsmState in fsmStates)
				{
					if (fsmState?.Actions == null)
					{
						continue;
					}
					bool flag = false;
					FsmStateAction[] actions = fsmState.Actions;
					foreach (FsmStateAction fsmStateAction in actions)
					{
						FsmOwnerDefault fsmOwnerDefault = null;
						string name = null;
						if (fsmStateAction is Tk2dPlayAnimation tk2dPlayAnimation)
						{
							fsmOwnerDefault = tk2dPlayAnimation.gameObject;
							name = tk2dPlayAnimation.clipName?.Value;
						}
						else if (fsmStateAction is Tk2dPlayAnimationV2 tk2dPlayAnimationV)
						{
							fsmOwnerDefault = tk2dPlayAnimationV.gameObject;
							name = tk2dPlayAnimationV.clipName?.Value;
						}
						if (fsmOwnerDefault != null && BindName(name))
						{
							GameObject ownerDefaultTarget = playMakerFSM.Fsm.GetOwnerDefaultTarget(fsmOwnerDefault);
							if ((bool)ownerDefaultTarget && s.Resolve(ownerDefaultTarget) == p && animator.GetClipByName(name) != null)
							{
								flag = true;
								break;
							}
						}
					}
					if (!flag)
					{
						continue;
					}
					actions = fsmState.Actions;
					foreach (FsmStateAction action in actions)
					{
						if (TryAudio(playMakerFSM, action, out AudioClip audioClip2, out AudioSource source, out float gain) && ClothName(audioClip2.name))
						{
							audioClip = audioClip2;
							audioSource = source;
							num = gain;
							break;
						}
					}
					if ((bool)audioClip && (bool)audioSource)
					{
						break;
					}
				}
				if ((bool)audioClip && (bool)audioSource)
				{
					break;
				}
			}
		}
		if (!audioClip || !audioSource)
		{
			HeroAudioController component = p.Hero.GetComponent<HeroAudioController>();
			audioSource = (component ? SilkAudio.Get(component) : null);
			audioClip = (audioSource ? audioSource.clip : null);
			num = 1f;
		}
		bool flag2 = (bool)audioClip && (bool)audioSource && ClothName(audioClip.name);
		if (!flag2)
		{
			if (!fallbackCloth)
			{
				fallbackCloth = AudioClip.Create("Local8 cloth rescue", 11520, 1, 24000, stream: false);
				if (!fallbackCloth.SetData(RescueClothSound.Samples(), 0))
				{
					UnityEngine.Object.Destroy(fallbackCloth);
					fallbackCloth = null;
					throw new InvalidOperationException("Rescue cloth samples could not be loaded.");
				}
				fallbackCloth.hideFlags = HideFlags.HideAndDontSave;
			}
			audioClip = fallbackCloth;
		}
		audio = root.AddComponent<AudioSource>();
		audio.playOnAwake = false;
		audio.loop = false;
		if (flag2)
		{
			audio.outputAudioMixerGroup = audioSource.outputAudioMixerGroup;
		}
		audio.spatialBlend = 0f;
		audio.pitch = 1f;
		audio.mute = false;
		float value = (audio.outputAudioMixerGroup ? 1f : s.Manager.GetImplicitCinematicVolume());
		audio.volume = 0.5f * (flag2 ? num : 1f) * Mathf.Clamp01(value);
		audio.clip = audioClip;
		return (flag2 ? "native " : "original fallback (native cloth unavailable) ") + audioClip.name + " gain=" + audio.volume + " 2D mixer=" + (audio.outputAudioMixerGroup ? audio.outputAudioMixerGroup.name : "game SFX volume");
	}

	internal override void Arrived(Vector3 at)
	{
		if (identity.Current && (bool)audio && (bool)audio.clip)
		{
			GameObject gameObject = new GameObject("Local8.RescueClothEnd.P" + (player.Index + 1));
			gameObject.transform.position = at;
			AudioSource audioSource = gameObject.AddComponent<AudioSource>();
			audioSource.playOnAwake = false;
			audioSource.loop = false;
			audioSource.clip = audio.clip;
			audioSource.outputAudioMixerGroup = audio.outputAudioMixerGroup;
			audioSource.volume = audio.volume;
			audioSource.pitch = audio.pitch;
			audioSource.mute = audio.mute;
			audioSource.spatialBlend = audio.spatialBlend;
			audioSource.minDistance = audio.minDistance;
			audioSource.maxDistance = audio.maxDistance;
			audioSource.rolloffMode = audio.rolloffMode;
			audioSource.Play();
			UnityEngine.Object.Destroy(gameObject, Mathf.Max(0.1f, audioSource.clip.length / Mathf.Max(0.1f, Mathf.Abs(audioSource.pitch))));
		}
	}

	private static bool TryAudio(PlayMakerFSM fsm, FsmStateAction action, out AudioClip? clip, out AudioSource? source, out float gain)
	{
		clip = null;
		source = null;
		gain = 1f;
		FsmFloat fsmFloat = null;
		if (action is AudioPlayerOneShotSingle audioPlayerOneShotSingle)
		{
			clip = audioPlayerOneShotSingle.audioClip?.Value as AudioClip;
			GameObject gameObject = audioPlayerOneShotSingle.audioPlayer?.Value;
			source = (gameObject ? gameObject.GetComponent<AudioSource>() : null);
			fsmFloat = audioPlayerOneShotSingle.volume;
		}
		else if (action is AudioPlayerOneShotSingleV2 audioPlayerOneShotSingleV)
		{
			clip = audioPlayerOneShotSingleV.audioClip?.Value as AudioClip;
			GameObject gameObject2 = audioPlayerOneShotSingleV.audioPlayer?.Value;
			source = (gameObject2 ? gameObject2.GetComponent<AudioSource>() : null);
			fsmFloat = audioPlayerOneShotSingleV.volume;
		}
		else
		{
			FsmOwnerDefault fsmOwnerDefault = null;
			if (action is AudioPlay audioPlay)
			{
				clip = audioPlay.oneShotClip?.Value as AudioClip;
				fsmOwnerDefault = audioPlay.gameObject;
				fsmFloat = audioPlay.volume;
			}
			else if (action is AudioPlaySimple audioPlaySimple)
			{
				clip = audioPlaySimple.oneShotClip?.Value as AudioClip;
				fsmOwnerDefault = audioPlaySimple.gameObject;
				fsmFloat = audioPlaySimple.volume;
			}
			else if (action is AudioPlaySimpleV2 audioPlaySimpleV)
			{
				clip = audioPlaySimpleV.oneShotClip?.Value as AudioClip;
				fsmOwnerDefault = audioPlaySimpleV.gameObject;
				fsmFloat = audioPlaySimpleV.volume;
			}
			else if (action is AudioPlayV2 audioPlayV)
			{
				clip = audioPlayV.oneShotClip?.Value as AudioClip;
				fsmOwnerDefault = audioPlayV.gameObject;
				fsmFloat = audioPlayV.volume;
			}
			else if (action is AudioPlayRandomSingle audioPlayRandomSingle)
			{
				clip = audioPlayRandomSingle.audioClip?.Value as AudioClip;
				GameObject gameObject3 = audioPlayRandomSingle.gameObject?.Value;
				source = (gameObject3 ? gameObject3.GetComponent<AudioSource>() : null);
			}
			if (fsmOwnerDefault != null)
			{
				GameObject ownerDefaultTarget = fsm.Fsm.GetOwnerDefaultTarget(fsmOwnerDefault);
				source = (ownerDefaultTarget ? ownerDefaultTarget.GetComponent<AudioSource>() : null);
			}
		}
		if (!clip && (bool)source)
		{
			clip = source.clip;
		}
		if (fsmFloat != null && !fsmFloat.IsNone && PartyMath.Finite(fsmFloat.Value))
		{
			gain = Mathf.Clamp01(fsmFloat.Value);
		}
		if ((bool)clip)
		{
			return source;
		}
		return false;
	}

	internal static void ReleaseAudio()
	{
		if ((bool)fallbackCloth)
		{
			UnityEngine.Object.Destroy(fallbackCloth);
		}
		fallbackCloth = null;
	}

	public override void Dispose()
	{
		GameObject gameObject = root;
		root = null;
		sprite = null;
		clip = null;
		audio = null;
		if ((object)gameObject == null || !gameObject)
		{
			return;
		}
		try
		{
			if (registered)
			{
				s.ForgetPooled(gameObject);
			}
		}
		finally
		{
			registered = false;
			UnityEngine.Object.Destroy(gameObject);
		}
	}
}
