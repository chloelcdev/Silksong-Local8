using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using HutongGames.PlayMaker;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Local8.Silksong.Diagnostics;

internal sealed class ReportCapture : IDisposable
{
	private const long MaxBytes = 33554432L;

	private readonly HeroController hero;

	private readonly int sceneHandle;

	private readonly string partial;

	private readonly object frameSummary;

	private readonly object? partySummary;

	private readonly object? startupSummary;

	private readonly object? gameplayHistory;

	private readonly HeroController[] partyHeroes;

	private readonly IEnumerator routine;

	private readonly FieldReader reader;

	private FileStream? stream;

	private StreamWriter? text;

	private JsonTextWriter? json;

	private bool disposed;

	private bool sizeLimited;

	private int fsms;

	private int states;

	private int components;

	private int primaryFsms;

	private int primaryFsmsFound;

	private int primaryComponentsFound;

	private bool primaryFsmIncomplete;

	internal bool Finished { get; private set; }

	internal string OutputPath { get; }

	internal string Status { get; private set; } = "Preparando informe...";

	internal Exception? Failure { get; private set; }

	internal ReportCapture(HeroController hero, string directory, object frameSummary, object? partySummary = null, object? startupSummary = null, object? gameplayHistory = null, HeroController[]? partyHeroes = null)
	{
		if (!hero || hero.playerData == null)
		{
			throw new InvalidOperationException("Entra en una partida antes de capturar.");
		}
		this.hero = hero;
		this.frameSummary = frameSummary;
		this.partySummary = partySummary;
		this.startupSummary = startupSummary;
		this.gameplayHistory = gameplayHistory;
		this.partyHeroes = partyHeroes ?? new HeroController[1] { hero };
		sceneHandle = SceneManager.GetActiveScene().handle;
		reader = new FieldReader(hero.transform);
		Directory.CreateDirectory(directory);
		string name = SceneManager.GetActiveScene().name;
		StringBuilder stringBuilder = new StringBuilder();
		string text = name;
		foreach (char c in text)
		{
			if (stringBuilder.Length < 60 && (char.IsLetterOrDigit(c) || c == '_' || c == '-'))
			{
				stringBuilder.Append(c);
			}
		}
		OutputPath = Path.Combine(directory, "Local8-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + stringBuilder?.ToString() + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
		partial = OutputPath + ".partial";
		routine = Capture();
	}

	internal void Tick()
	{
		if (Finished || disposed)
		{
			return;
		}
		try
		{
			if (!hero || SceneManager.GetActiveScene().handle != sceneHandle)
			{
				Cancel("Captura cancelada al cambiar de escena. Captura de nuevo cuando estés en la sala.");
				return;
			}
			long timestamp = Stopwatch.GetTimestamp();
			do
			{
				if (!routine.MoveNext())
				{
					Finished = true;
					Status = (sizeLimited ? "Informe parcial guardado (se indica el límite): " : "Informe guardado: ") + Path.GetFileName(OutputPath);
					CloseFiles();
					break;
				}
			}
			while ((double)(Stopwatch.GetTimestamp() - timestamp) * 1000.0 / (double)Stopwatch.Frequency < 3.0);
		}
		catch (Exception ex)
		{
			Exception ex2 = (Failure = ex);
			Cancel("No se pudo completar el informe: " + ex2.GetType().Name + ". Revisa el log de BepInEx.");
		}
	}

	private IEnumerator Capture()
	{
		stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
		text = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 16384, leaveOpen: true);
		json = new JsonTextWriter(text)
		{
			Formatting = Formatting.None,
			CloseOutput = false
		};
		JsonWriter w = json;
		w.WriteStartObject();
		FieldReader.Property(w, "schema", 3);
		FieldReader.Property(w, "probe", "0.145.0-preview147");
		FieldReader.Property(w, "mode", "Passive diagnostic capture; Local8 co-op may be active. F8 owns the cursor and blocks player input.");
		FieldReader.Property(w, "utcStarted", DateTime.UtcNow.ToString("O"));
		FieldReader.Property(w, "gameVersion", Application.version);
		FieldReader.Property(w, "unityVersion", Application.unityVersion);
		FieldReader.Property(w, "activeScene", SceneManager.GetActiveScene().name);
		FieldReader.Property(w, "sampling", "Incremental, live observations; values across records need not be simultaneous.");
		FieldReader.Property(w, "capturePriority", "Bounded gameplay history, party and appearance coverage, compact actors for P1-P8, primary state and equipment, primary FSMs, compact owned components, shared managers/camera, world FSMs. Mesh buffers and animation libraries are omitted.");
		w.WritePropertyName("startup");
		new JsonSerializer().Serialize(w, startupSummary);
		w.WritePropertyName("gameplayHistory");
		new JsonSerializer().Serialize(w, gameplayHistory);
		w.WritePropertyName("local8Session");
		new JsonSerializer().Serialize(w, partySummary);
		w.WritePropertyName("partyActors");
		w.WriteStartArray();
		HeroController[] array = partyHeroes;
		foreach (HeroController heroController in array)
		{
			if (!heroController)
			{
				continue;
			}
			w.WriteStartObject();
			w.WritePropertyName("object");
			reader.WriteObject(w, heroController);
			w.WritePropertyName("position");
			reader.BeginRecord(32);
			reader.WriteValue(w, heroController.transform.position, 1);
			w.WritePropertyName("playerState");
			WriteSelected(w, heroController.playerData, typeof(PlayerData), new string[5] { "health", "silk", "atBench", "CurrentCrestID", "isInventoryOpen" });
			w.WritePropertyName("heroState");
			WriteSelected(w, heroController.cState, heroController.cState.GetType(), new string[7] { "onGround", "dead", "hazardDeath", "hazardRespawning", "transitioning", "isInCutsceneMovement", "facingRight" });
			w.WritePropertyName("sprites");
			w.WriteStartArray();
			int num = 0;
			tk2dSprite[] componentsInChildren = heroController.GetComponentsInChildren<tk2dSprite>(includeInactive: true);
			foreach (tk2dSprite tk2dSprite2 in componentsInChildren)
			{
				if ((bool)tk2dSprite2 && num++ < 256)
				{
					w.WriteStartObject();
					w.WritePropertyName("object");
					reader.WriteObject(w, tk2dSprite2);
					WriteSprite(w, tk2dSprite2);
					w.WriteEndObject();
				}
			}
			w.WriteEndArray();
			w.WriteEndObject();
			yield return null;
		}
		w.WriteEndArray();
		w.WritePropertyName("recentFrameDeltasBeforeCapture");
		new JsonSerializer().Serialize(w, frameSummary);
		w.WritePropertyName("plugins");
		w.WriteStartArray();
		foreach (PluginInfo value in Chainloader.PluginInfos.Values)
		{
			w.WriteStartObject();
			FieldReader.Property(w, "id", value.Metadata.GUID);
			FieldReader.Property(w, "name", value.Metadata.Name);
			FieldReader.Property(w, "version", value.Metadata.Version.ToString());
			w.WriteEndObject();
		}
		w.WriteEndArray();
		yield return null;
		w.WritePropertyName("assemblyInputs");
		w.WriteStartArray();
		Assembly[] array2 = new Assembly[4]
		{
			typeof(HeroController).Assembly,
			typeof(PlayMakerFSM).Assembly,
			typeof(UnityEngine.Object).Assembly,
			typeof(Plugin).Assembly
		};
		foreach (Assembly assembly in array2)
		{
			w.WriteStartObject();
			FieldReader.Property(w, "name", assembly.GetName().Name);
			FieldReader.Property(w, "version", assembly.GetName().Version?.ToString());
			FieldReader.Property(w, "mvid", assembly.ManifestModule.ModuleVersionId.ToString());
			FieldReader.Property(w, "sha256OnDisk", HashAssembly(assembly));
			w.WriteEndObject();
			yield return null;
		}
		w.WriteEndArray();
		w.WritePropertyName("contracts");
		WriteContracts(w);
		yield return null;
		w.WritePropertyName("primaryHero");
		w.WriteStartObject();
		w.WritePropertyName("object");
		reader.WriteObject(w, hero);
		w.WritePropertyName("fields");
		reader.WriteFields(w, hero, hero.GetType(), includeStatic: false);
		w.WritePropertyName("staticFieldsAlreadyInitialized");
		reader.WriteFields(w, null, typeof(HeroController), includeStatic: true, 1);
		w.WritePropertyName("playerStateFields");
		WritePlayerState(w);
		w.WritePropertyName("equipmentRuntime");
		WriteEquipmentRuntime(w);
		w.WriteEndObject();
		yield return null;
		PlayMakerFSM[] componentsInChildren2 = hero.GetComponentsInChildren<PlayMakerFSM>(includeInactive: true);
		primaryFsmsFound = componentsInChildren2.Length;
		w.WritePropertyName("primaryStateMachines");
		w.WriteStartArray();
		PlayMakerFSM[] array3 = componentsInChildren2;
		foreach (PlayMakerFSM playMakerFSM in array3)
		{
			if (BudgetLimit() || fsms >= 1500)
			{
				sizeLimited = true;
				break;
			}
			if ((bool)playMakerFSM)
			{
				IEnumerator machine = WriteMachine(w, playMakerFSM, "primary");
				while (machine.MoveNext())
				{
					yield return null;
				}
				primaryFsms++;
			}
		}
		w.WriteEndArray();
		w.WritePropertyName("primaryComponents");
		w.WriteStartArray();
		Component[] componentsInChildren3 = hero.GetComponentsInChildren<Component>(includeInactive: true);
		primaryComponentsFound = componentsInChildren3.Length;
		Component[] array4 = componentsInChildren3;
		foreach (Component component in array4)
		{
			if (BudgetLimit() || components >= 16384)
			{
				sizeLimited = true;
				break;
			}
			if (!component)
			{
				continue;
			}
			w.WriteStartObject();
			w.WritePropertyName("object");
			reader.WriteObject(w, component);
			w.WritePropertyName("interfaces");
			w.WriteStartArray();
			Type[] interfaces = component.GetType().GetInterfaces();
			foreach (Type type in interfaces)
			{
				w.WriteValue(type.FullName);
			}
			w.WriteEndArray();
			if (component is Behaviour behaviour)
			{
				FieldReader.Property(w, "enabled", behaviour.enabled);
			}
			if (component is Rigidbody2D rigidbody2D)
			{
				FieldReader.Property(w, "bodyType", rigidbody2D.bodyType.ToString());
				FieldReader.Property(w, "simulated", rigidbody2D.simulated);
				FieldReader.Property(w, "gravityScale", rigidbody2D.gravityScale);
				w.WritePropertyName("linearVelocity");
				reader.WriteValue(w, rigidbody2D.linearVelocity, 1);
			}
			if (component is tk2dBaseSprite sprite)
			{
				WriteSprite(w, sprite);
			}
			else if (component is tk2dSpriteAnimator tk2dSpriteAnimator2)
			{
				w.WritePropertyName("animation");
				WriteSelected(w, tk2dSpriteAnimator2, tk2dSpriteAnimator2.GetType(), new string[7] { "defaultClipId", "isRealtime", "playAutomatically", "clipTime", "clipFps", "previousFrame", "state" });
				object obj = reader.Read(tk2dSpriteAnimator2, tk2dSpriteAnimator2.GetType(), "currentClip");
				w.WritePropertyName("currentClip");
				if (obj == null)
				{
					w.WriteNull();
				}
				else
				{
					WriteSelected(w, obj, obj.GetType(), new string[4] { "name", "fps", "wrapMode", "loopStart" });
				}
			}
			else if (component is MonoBehaviour && !(component is PlayMakerFSM) && !(component is HeroController) && !(component is tk2dSpriteAnimation))
			{
				w.WritePropertyName("fields");
				reader.WriteFields(w, component, component.GetType(), includeStatic: false, 1, 256);
			}
			w.WriteEndObject();
			components++;
			Status = "Componentes de Hornet: " + components;
			yield return null;
		}
		w.WriteEndArray();
		w.WritePropertyName("sharedManagerFields");
		w.WriteStartArray();
		Component gm = reader.Read(hero, typeof(HeroController), "gm") as Component;
		if ((bool)gm)
		{
			WriteManager(w, gm);
			yield return null;
		}
		if ((bool)gm)
		{
			InputHandler component2 = gm.GetComponent<InputHandler>();
			if ((bool)component2)
			{
				WriteManager(w, component2);
				yield return null;
			}
		}
		ToolItemManager[] array5 = Resources.FindObjectsOfTypeAll<ToolItemManager>();
		foreach (ToolItemManager toolItemManager in array5)
		{
			if ((bool)toolItemManager && IsLive(toolItemManager.gameObject))
			{
				WriteManager(w, toolItemManager);
				yield return null;
			}
		}
		w.WriteEndArray();
		w.WritePropertyName("cameraComponents");
		w.WriteStartArray();
		string[] array6 = new string[3] { "CameraController", "CameraTarget", "CameraLockArea" };
		foreach (string name in array6)
		{
			Type type2 = typeof(HeroController).Assembly.GetType(name, throwOnError: false);
			if (type2 == null || !typeof(Component).IsAssignableFrom(type2))
			{
				continue;
			}
			UnityEngine.Object[] array7 = Resources.FindObjectsOfTypeAll(type2);
			for (int k = 0; k < array7.Length; k++)
			{
				if (array7[k] is Component component3 && (bool)component3 && IsLive(component3.gameObject))
				{
					w.WriteStartObject();
					w.WritePropertyName("object");
					reader.WriteObject(w, component3);
					w.WritePropertyName("fields");
					reader.WriteFields(w, component3, type2, includeStatic: false);
					w.WriteEndObject();
					yield return null;
				}
			}
		}
		w.WriteEndArray();
		w.WritePropertyName("stateMachines");
		w.WriteStartArray();
		PlayMakerFSM[] array8 = Resources.FindObjectsOfTypeAll<PlayMakerFSM>();
		array3 = array8;
		foreach (PlayMakerFSM playMakerFSM2 in array3)
		{
			if (BudgetLimit() || fsms >= 1500)
			{
				sizeLimited = true;
				break;
			}
			if ((bool)playMakerFSM2 && !(playMakerFSM2.transform == hero.transform) && !playMakerFSM2.transform.IsChildOf(hero.transform) && IsLive(playMakerFSM2.gameObject))
			{
				IEnumerator machine = WriteMachine(w, playMakerFSM2, "world");
				while (machine.MoveNext())
				{
					yield return null;
				}
			}
		}
		w.WriteEndArray();
		FieldReader.Property(w, "utcFinished", DateTime.UtcNow.ToString("O"));
		FieldReader.Property(w, "componentCount", components);
		FieldReader.Property(w, "fsmCount", fsms);
		FieldReader.Property(w, "stateCount", states);
		FieldReader.Property(w, "primaryFsmCount", primaryFsms);
		FieldReader.Property(w, "primaryFsmsFound", primaryFsmsFound);
		FieldReader.Property(w, "primaryFsmGroupComplete", primaryFsms == primaryFsmsFound && !primaryFsmIncomplete);
		FieldReader.Property(w, "primaryComponentsFound", primaryComponentsFound);
		FieldReader.Property(w, "reportSizeOrItemLimitReached", sizeLimited);
		FieldReader.Property(w, "boundedValues", reader.TruncatedValues);
		FieldReader.Property(w, "failedFieldReads", reader.FailedReads);
		FieldReader.Property(w, "recordValueBudgetHits", reader.BudgetLimitedRecords);
		FieldReader.Property(w, "ownerGraphReferences", reader.GraphReferences);
		w.WriteEndObject();
		json.Flush();
		text.Flush();
		stream.Flush();
		CloseFiles();
		File.Move(partial, OutputPath);
	}

	private IEnumerator WriteMachine(JsonWriter w, PlayMakerFSM component, string scope)
	{
		Fsm fsm = reader.Read(component, typeof(PlayMakerFSM), "fsm") as Fsm;
		w.WriteStartObject();
		w.WritePropertyName("object");
		reader.WriteObject(w, component);
		FieldReader.Property(w, "scope", scope);
		FieldReader.Property(w, "enabled", component.enabled);
		if (fsm == null)
		{
			FieldReader.Property(w, "rawFsmMissing", true);
			if (scope == "primary")
			{
				primaryFsmIncomplete = true;
			}
			w.WriteEndObject();
			fsms++;
			yield break;
		}
		FieldReader.Property(w, "name", fsm.Name);
		FieldReader.Property(w, "initialized", fsm.Initialized);
		FieldReader.Property(w, "activeState", fsm.ActiveStateName);
		FieldReader.Property(w, "startState", fsm.StartState);
		w.WritePropertyName("template");
		reader.WriteObject(w, component.FsmTemplate);
		w.WritePropertyName("variables");
		reader.WriteFields(w, fsm.Variables, typeof(FsmVariables), includeStatic: false, 3, 4096);
		reader.BeginRecord();
		w.WritePropertyName("globalTransitions");
		reader.WriteValue(w, fsm.GlobalTransitions, 3);
		FsmState[] array = fsm.States ?? Array.Empty<FsmState>();
		FieldReader.Property(w, "statesFound", array.Length);
		int captured = 0;
		bool stateLimit = false;
		w.WritePropertyName("states");
		w.WriteStartArray();
		FsmState[] array2 = array;
		foreach (FsmState fsmState in array2)
		{
			if (fsmState == null)
			{
				continue;
			}
			if (BudgetLimit() || captured >= 1024)
			{
				sizeLimited = true;
				stateLimit = true;
				break;
			}
			w.WriteStartObject();
			FieldReader.Property(w, "name", fsmState.Name);
			reader.BeginRecord();
			w.WritePropertyName("transitions");
			reader.WriteValue(w, fsmState.Transitions, 3);
			FsmStateAction[] loaded = reader.Read(fsmState, typeof(FsmState), "actions") as FsmStateAction[];
			FieldReader.Property(w, "actionsLoaded", loaded != null);
			if (loaded != null)
			{
				FieldReader.Property(w, "actionsFound", loaded.Length);
				w.WritePropertyName("actions");
				w.WriteStartArray();
				int actionCount = 0;
				FsmStateAction[] array3 = loaded;
				foreach (FsmStateAction fsmStateAction in array3)
				{
					if (actionCount >= 512 || BudgetLimit())
					{
						sizeLimited = true;
						stateLimit = true;
						break;
					}
					actionCount++;
					if (fsmStateAction == null)
					{
						w.WriteNull();
						continue;
					}
					w.WriteStartObject();
					FieldReader.Property(w, "type", fsmStateAction.GetType().FullName);
					w.WritePropertyName("fields");
					reader.WriteFields(w, fsmStateAction, fsmStateAction.GetType(), includeStatic: false, 2, 512);
					w.WriteEndObject();
					yield return null;
				}
				w.WriteEndArray();
				FieldReader.Property(w, "actionsComplete", actionCount == loaded.Length);
			}
			else
			{
				reader.BeginRecord(4096);
				w.WritePropertyName("serializedActionData");
				reader.WriteValue(w, reader.Read(fsmState, typeof(FsmState), "actionData"), 2);
			}
			w.WriteEndObject();
			captured++;
			states++;
			Status = "FSM de Hornet: " + primaryFsms + "/" + primaryFsmsFound + " · estados: " + states;
			yield return null;
		}
		w.WriteEndArray();
		FieldReader.Property(w, "statesComplete", !stateLimit);
		if (stateLimit && scope == "primary")
		{
			primaryFsmIncomplete = true;
		}
		w.WriteEndObject();
		fsms++;
		yield return null;
	}

	private bool BudgetLimit()
	{
		if (stream == null || text == null || json == null)
		{
			return false;
		}
		return stream.Position >= 33554432;
	}

	private void WriteSelected(JsonWriter w, object instance, Type type, string[] names)
	{
		w.WriteStartObject();
		foreach (string name in names)
		{
			reader.BeginRecord(64);
			w.WritePropertyName(name);
			reader.WriteValue(w, reader.Read(instance, type, name), 0);
		}
		w.WriteEndObject();
	}

	private void WriteSprite(JsonWriter w, tk2dBaseSprite sprite)
	{
		w.WritePropertyName("sprite");
		WriteSelected(w, sprite, sprite.GetType(), new string[5] { "collection", "_spriteId", "_color", "_scale", "materialKeywords" });
		Renderer component = sprite.GetComponent<Renderer>();
		if ((bool)component)
		{
			Material sharedMaterial = component.sharedMaterial;
			w.WritePropertyName("rendering");
			w.WriteStartObject();
			FieldReader.Property(w, "enabled", component.enabled);
			FieldReader.Property(w, "shader", ((bool)sharedMaterial && (bool)sharedMaterial.shader) ? sharedMaterial.shader.name : "");
			Texture texture = (((bool)sharedMaterial && sharedMaterial.HasProperty("_MainTex")) ? sharedMaterial.mainTexture : null);
			FieldReader.Property(w, "atlas", texture ? texture.name : "");
			FieldReader.Property(w, "width", texture ? texture.width : 0);
			FieldReader.Property(w, "height", texture ? texture.height : 0);
			w.WriteEndObject();
		}
	}

	private void WriteManager(JsonWriter w, Component manager)
	{
		w.WriteStartObject();
		w.WritePropertyName("object");
		reader.WriteObject(w, manager);
		w.WritePropertyName("instanceFields");
		if (manager is GameManager)
		{
			w.WriteStartObject();
			string[] array = new string[10] { "<hero_ctrl>k__BackingField", "<inputHandler>k__BackingField", "gameState", "isPaused", "isLoading", "entryGateName", "heroPrefabHandle", "UnloadingLevel", "SceneInit", "NextSceneWillActivate" };
			foreach (string name in array)
			{
				FieldInfo fieldInfo = reader.Find(manager.GetType(), name);
				if (!(fieldInfo == null))
				{
					reader.BeginRecord();
					w.WritePropertyName(name);
					reader.WriteValue(w, fieldInfo.GetValue(manager), 2);
				}
			}
			w.WriteEndObject();
		}
		else
		{
			reader.WriteFields(w, manager, manager.GetType(), includeStatic: false);
			w.WritePropertyName("staticFieldsAlreadyInitialized");
			reader.WriteFields(w, null, manager.GetType(), includeStatic: true);
		}
		w.WriteEndObject();
	}

	private void WritePlayerState(JsonWriter w)
	{
		string[] array = new string[28]
		{
			"health", "maxHealth", "maxHealthBase", "healthBlue", "damagedBlue", "damagedPurple", "prevHealth", "silk", "silkMax", "silkRegenMax",
			"silkParts", "IsSilkSpoolBroken", "atBench", "hazardRespawnLocation", "hazardRespawnFacing", "isInvincible", "isInventoryOpen", "disablePause", "CurrentCrestID", "PreviousCrestID",
			"IsCurrentCrestTemp", "ToolEquips", "ExtraToolEquips", "Tools", "ToolLiquids", "toolAmountsOverride", "LightningToolToggle", "MaggotCharmHits"
		};
		w.WriteStartObject();
		string[] array2 = array;
		foreach (string name in array2)
		{
			reader.BeginRecord(4096);
			w.WritePropertyName(name);
			reader.WriteValue(w, reader.Read(hero.playerData, typeof(PlayerData), name), 4);
		}
		w.WriteEndObject();
	}

	private void WriteEquipmentRuntime(JsonWriter w)
	{
		w.WriteStartObject();
		string[] array = new string[4] { "ToolEquips", "ExtraToolEquips", "Tools", "ToolLiquids" };
		foreach (string name in array)
		{
			object obj = reader.Read(hero.playerData, typeof(PlayerData), name);
			object value = ((obj == null) ? null : reader.Read(obj, obj.GetType(), "RuntimeData"));
			reader.BeginRecord(8192);
			w.WritePropertyName(name);
			reader.WriteValue(w, value, 3);
		}
		w.WriteEndObject();
	}

	private static void WriteContracts(JsonWriter w)
	{
		Type[] array = new Type[9]
		{
			typeof(HeroController),
			typeof(PlayerData),
			typeof(InputHandler),
			typeof(ToolItemManager),
			typeof(ToolItem),
			typeof(ToolCrest),
			typeof(HeroBox),
			typeof(PlayMakerFSM),
			typeof(FsmState)
		};
		w.WriteStartArray();
		Type[] array2 = array;
		foreach (Type type in array2)
		{
			w.WriteStartObject();
			FieldReader.Property(w, "type", type.FullName);
			w.WritePropertyName("fields");
			w.WriteStartArray();
			FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (FieldInfo fieldInfo in fields)
			{
				w.WriteStartObject();
				FieldReader.Property(w, "name", fieldInfo.Name);
				FieldReader.Property(w, "type", fieldInfo.FieldType.FullName);
				FieldReader.Property(w, "static", fieldInfo.IsStatic);
				FieldReader.Property(w, "readonly", fieldInfo.IsInitOnly);
				w.WriteEndObject();
			}
			w.WriteEndArray();
			w.WritePropertyName("declaredMethods");
			w.WriteStartArray();
			MethodInfo[] methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo in methods)
			{
				w.WriteValue(methodInfo.ToString());
			}
			w.WriteEndArray();
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	private static bool IsLive(GameObject go)
	{
		if (go.scene.IsValid())
		{
			return go.scene.isLoaded;
		}
		return false;
	}

	internal static string HashAssembly(Assembly assembly)
	{
		try
		{
			if (string.IsNullOrEmpty(assembly.Location) || !File.Exists(assembly.Location))
			{
				return "<dynamic or unavailable>";
			}
			using FileStream inputStream = File.OpenRead(assembly.Location);
			using SHA256 sHA = SHA256.Create();
			return BitConverter.ToString(sHA.ComputeHash(inputStream)).Replace("-", "").ToLowerInvariant();
		}
		catch (IOException)
		{
			return "<unreadable>";
		}
		catch (UnauthorizedAccessException)
		{
			return "<unreadable>";
		}
	}

	internal void Cancel(string status)
	{
		if (!disposed)
		{
			Finished = true;
			Status = status;
			Dispose();
			if (Failure != null)
			{
				Status += " Revisa el log de BepInEx.";
			}
		}
	}

	private void CloseFiles()
	{
		JsonTextWriter jsonTextWriter = json;
		json = null;
		StreamWriter streamWriter = text;
		text = null;
		FileStream fileStream = stream;
		stream = null;
		try
		{
			jsonTextWriter?.Close();
		}
		finally
		{
			try
			{
				streamWriter?.Dispose();
			}
			finally
			{
				fileStream?.Dispose();
			}
		}
	}

	public void Dispose()
	{
		if (disposed)
		{
			return;
		}
		disposed = true;
		try
		{
			(routine as IDisposable)?.Dispose();
		}
		catch (Exception ex)
		{
			Failure = ((Failure == null) ? ex : new AggregateException(Failure, ex));
		}
		try
		{
			CloseFiles();
		}
		catch (Exception ex2)
		{
			Failure = ((Failure == null) ? ex2 : new AggregateException(Failure, ex2));
		}
		try
		{
			if (File.Exists(partial))
			{
				File.Delete(partial);
			}
		}
		catch (Exception ex3)
		{
			Failure = ((Failure == null) ? ex3 : new AggregateException(Failure, ex3));
		}
	}
}
