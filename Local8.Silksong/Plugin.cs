using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using GlobalEnums;
using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Diagnostics;
using Local8.Silksong.Native;
using Local8.Silksong.UI;
using UnityEngine;

namespace Local8.Silksong;

[BepInPlugin("io.github.raulsb-code.silksonglocal8", "Silksong 8 Player Mod — Preview 147", "0.145.0")]
[BepInDependency("com.cometcake575.architect", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
	internal const string Build = "0.145.0-preview147";

	private readonly FrameWindow frames = new FrameWindow();

	private ConfigEntry<KeyboardShortcut> menuKey;

	private ReportCapture? capture;

	private LocalSession? session;

	private PartyPanel? panel;

	private PartyEquipmentBoard? inventoryGear;

	private PartyHud? hud;

	private PanelCursor? cursor;

	private bool open;

	private bool unavailable;

	private bool loggedCapture;

	private readonly PanelInput fallbackInput = new PanelInput();

	private readonly PanelPause fallbackPause = new PanelPause();

	private readonly TitlePartyButton titleParty = new TitlePartyButton();

	private readonly TitleMenuInput titleInput = new TitleMenuInput();

	private Action? afterTitleRelease;

	private GameplayTrace? trace;

	private readonly DisplayPresentation display = new DisplayPresentation();

	private bool applicationPaused;

	private bool resetPointer;

	private int menuCapture;

	private string status = "";

	private string nativeFailure = "";

	private string nativeDetail = "";

	private GUIStyle? body;

	private GUIStyle? button;

	private bool cursorHeld;

	private string ReportsDirectory => Path.Combine(Paths.BepInExRootPath, "Local8-Reports");

	private void Awake()
	{
		HangWatchdog.Start(ReportsDirectory);
		menuKey = Config.Bind("Interface", "MenuKey", new KeyboardShortcut(KeyCode.F8), "Abre el menú cooperativo.");
		testWarp = new TestWarp(Config, Logger);
		EnsureTrace();
		CreateSession();
		Logger.LogInfo("Silksong 8 Player Mod 0.145.0-preview147 · native integration preview for 1.0.30000. Unity gameplay validation pending.");
		Logger.LogInfo("DLL sha256=" + ReportCapture.HashAssembly(typeof(Plugin).Assembly) + " gameMvid=" + typeof(HeroController).Module.ModuleVersionId.ToString());
	}

	private void EnsureTrace()
	{
		if (trace != null)
		{
			return;
		}
		try
		{
			trace = new GameplayTrace(Config, ReportsDirectory, Logger);
		}
		catch (Exception ex)
		{
			Logger.LogWarning("Historial Local8: " + ex.GetBaseException().Message);
		}
	}

	private void CreateSession()
	{
		if (unavailable)
		{
			return;
		}
		EnsureTrace();
		try
		{
			session = new LocalSession(Config, Logger)
			{
				Trace = trace
			};
			NativeMenuAudio.Configure(session.Settings.MenuSounds);
			hud = new PartyHud(session, display);
			inventoryGear = new PartyEquipmentBoard(session, session.Inventory.DismissEquipment, inventory: true);
			panel = new PartyPanel(session, () =>
			{
				SetPanel(value: false);
			}, BeginCapture, OpenReports, () => status + ((trace == null) ? "" : ("\n" + trace.Status)), hud, OpenPrimaryControls);
			session.SetPanel(open);
		}
		catch (Exception ex)
		{
			unavailable = true;
			nativeFailure = ex.GetBaseException().Message;
			nativeDetail = ex.ToString();
			Logger.LogError("Local8 native integration unavailable: " + ex);
		}
	}

	private TestWarp? testWarp;

	private bool hookInstallBegun;

	private void StepHookInstall()
	{
		if (session == null || unavailable)
		{
			return;
		}
		if (!hookInstallBegun)
		{
			hookInstallBegun = true;
			if (!session.Settings.InstallHooksAtStartup.Value)
			{
				Logger.LogInfo("HOOKS startup install disabled; patches will be applied when co-op binds");
				return;
			}
			try
			{
				NativeHooks.BeginStartupInstall(Logger);
			}
			catch (Exception ex)
			{
				Logger.LogError("HOOKS could not plan the startup install (will install when co-op binds): " + ex);
			}
			return;
		}
		GameManager silentInstance = GameManager.SilentInstance;
		bool flag = (bool)silentInstance && silentInstance.IsGameplayScene() && silentInstance.GameState == GameState.PLAYING;
		NativeHooks.Step(flag ? 2.5 : 14.0);
	}

	private int tickFailures;

	private readonly System.Collections.Generic.HashSet<string> loggedTickErrors = new System.Collections.Generic.HashSet<string>();

	// One bad frame (e.g. touching an object Unity destroyed mid-frame) used to end the whole co-op
	// session. Skip the frame and keep going; only give up if every frame keeps failing (~2 s).
	private bool TolerateTickFailure(Exception ex)
	{
		tickFailures++;
		if (tickFailures > 120)
		{
			return false;
		}
		string key = ex.GetType().Name + ":" + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim();
		if (loggedTickErrors.Count < 200 && loggedTickErrors.Add(key))
		{
			Logger.LogWarning("Local8 tick error (session kept running): " + ex);
		}
		return true;
	}

	private void Update()
	{
		StepHookInstall();
		try
		{
			testWarp?.Tick();
		}
		catch (Exception ex)
		{
			Logger.LogWarning("TESTWARP failed: " + ex.GetBaseException().Message);
		}
		HangWatchdog.Beat(GameManager.SilentInstance ? GameManager.SilentInstance.sceneName : null, null);
		RefreshDisplay();
		UpdateTitleInput();
		if (display.Interactive && afterTitleRelease != null && !titleInput.Held)
		{
			Action work = afterTitleRelease;
			afterTitleRelease = null;
			Attempt("ajustes de P1", work);
		}
		if (display.Interactive && menuKey.Value.IsDown())
		{
			SetPanel(!open);
		}
		if (session == null && !unavailable)
		{
			CreateSession();
		}
		if (open && display.Interactive)
		{
			try
			{
				panel?.Tick();
			}
			catch (Exception ex)
			{
				status = LocalText.UserError(ex.Message);
				Logger.LogError(ex);
			}
		}
		try
		{
			session?.UpdatePanel();
			session?.Tick();
			hud?.Refresh();
			tickFailures = 0;
		}
		catch (Exception ex2) when (TolerateTickFailure(ex2))
		{
		}
		catch (Exception ex2)
		{
			Logger.LogError("Local8 session stopped: " + ex2);
			status = "Fallo de la sesión cooperativa. Consulta el informe para ver los detalles.";
			ReleaseSession();
			unavailable = true;
			nativeFailure = status;
			nativeDetail = ex2.ToString();
		}
		SyncInventoryGear();
		if (session == null)
		{
			Attempt("controles de diagnóstico", () =>
			{
				fallbackInput.TickPrimary(open);
			});
			Attempt("pausa de diagnóstico", () =>
			{
				fallbackPause.Tick(open);
			});
		}
		if (capture != null && !capture.Finished)
		{
			capture.Tick();
			status = capture.Status;
		}
		ReportCapture? reportCapture = capture;
		if (reportCapture != null && reportCapture.Finished && !loggedCapture)
		{
			loggedCapture = true;
			if (capture.Failure != null)
			{
				Logger.LogError(capture.Failure);
			}
			else
			{
				Logger.LogInfo(capture.Status);
			}
		}
		if (!open)
		{
			frames.Add(Time.unscaledDeltaTime);
		}
	}

	private void Attempt(string action, Action work)
	{
		try
		{
			work();
		}
		catch (Exception ex)
		{
			status = LocalText.UserError(ex.GetBaseException().Message);
			Logger.LogError(action + ": " + ex);
		}
	}

	private void SetPanel(bool value, bool force = false)
	{
		if (!value && !force && open)
		{
			PartyPanel? partyPanel = panel;
			if (partyPanel != null && !partyPanel.RequestClose())
			{
				return;
			}
		}
		if (value == open && !force)
		{
			return;
		}
		open = value;
		hud?.InvalidatePresentation();
		UpdateTitleInput();
		trace?.Record("menu", open ? "F8 opened" : "F8 closed");
		if (!open)
		{
			Attempt("cerrar el editor", () =>
			{
				panel?.Closed();
			});
		}
		Attempt("actualizar el panel", () =>
		{
			session?.SetPanel(open);
		});
		if (session == null)
		{
			Attempt("controles de diagnóstico", () =>
			{
				fallbackInput.TickPrimary(open);
			});
			Attempt("pausa de diagnóstico", () =>
			{
				fallbackPause.Tick(open);
			});
		}
		SyncInventoryGear();
		if (!force)
		{
			NativeMenuAudio.Play(open ? MenuSound.Open : MenuSound.Close);
		}
	}

	private void SyncInventoryGear()
	{
		if (inventoryGear != null)
		{
			try
			{
				LocalSession? localSession = session;
				if (localSession != null && localSession.Inventory.EquipmentVisible)
				{
					if (!inventoryGear.Active)
					{
						inventoryGear.Open();
					}
					inventoryGear.Tick();
				}
				else if (inventoryGear.Active)
				{
					inventoryGear.Closed();
				}
			}
			catch (Exception ex)
			{
				session?.Inventory.DismissEquipment();
				Attempt("cerrar el equipo del inventario", inventoryGear.Closed);
				Logger.LogError("Local8 inventory equipment: " + ex);
			}
		}
		bool wantsCursor = open || (inventoryGear?.Active ?? false);
		if (wantsCursor == cursorHeld)
		{
			return;
		}
		Attempt("actualizar el ratón", () =>
		{
			if (wantsCursor)
			{
				if (cursor == null)
				{
					cursor = new PanelCursor();
				}
				cursor.Open();
			}
			else
			{
				cursor?.Close();
			}
			cursorHeld = wantsCursor;
		});
	}

	private void FixedUpdate()
	{
		try
		{
			LocalSession? localSession = session;
			if (localSession != null && localSession.Bound && !session.PanelOpen && !session.Inventory.Active && !session.Manager.isPaused && Application.isFocused)
			{
				SharedWeakness.FixedTick(session);
			}
			ShadowScripts.FixedTick(session);
		}
		catch (Exception ex)
		{
			Logger.LogError("Local8 weak event physics: " + ex);
			status = "Evento del grupo: " + ex.Message;
		}
	}

	private void LateUpdate()
	{
		try
		{
			ShadowScripts.LateTick(session);
		}
		catch (Exception ex)
		{
			Logger.LogError("Local8 script copies (late): " + ex);
		}
		session?.PresentArrival();
		trace?.Tick(session);
		if (cursorHeld && display.Interactive)
		{
			Attempt("mantener el ratón", () =>
			{
				cursor?.KeepAvailable();
			});
		}
	}

	private void OnApplicationFocus(bool focused)
	{
		HangWatchdog.Suspend(!focused);
		RefreshDisplay(focused);
		if (display.Interactive && cursorHeld)
		{
			Attempt("recuperar el ratón", () =>
			{
				cursor?.KeepAvailable();
			});
		}
	}

	private void OnApplicationPause(bool paused)
	{
		HangWatchdog.Suspend(paused);
		applicationPaused = paused;
		RefreshDisplay();
	}

	private void RefreshDisplay(bool? focus = null)
	{
		int width = Screen.width;
		int height = Screen.height;
		FullScreenMode fullScreenMode = Screen.fullScreenMode;
		bool flag = focus ?? Application.isFocused;
		if (!display.Observe(width, height, (int)fullScreenMode, flag, applicationPaused))
		{
			return;
		}
		if (!display.Interactive && session != null)
		{
			PlayerSlot[] slots = session.Slots;
			for (int i = 0; i < slots.Length; i++)
			{
				slots[i].ClearNailArtInput();
			}
		}
		resetPointer = true;
		hud?.InvalidatePresentation();
		panel?.DisplayChanged();
		inventoryGear?.DisplayChanged();
		trace?.Record("display", $"{width}x{height} mode={fullScreenMode} focused={flag} paused={applicationPaused}");
	}

	private void BeginCapture()
	{
		if (capture != null && !capture.Finished)
		{
			return;
		}
		capture?.Dispose();
		capture = null;
		try
		{
			LocalSession? localSession = session;
			HeroController heroController = ((localSession != null && localSession.Bound) ? session.Primary.Hero : HeroController.UnsafeInstance);
			if (!heroController || heroController.playerData == null)
			{
				status = "Entra primero en una partida.";
				return;
			}
			string reportsDirectory = ReportsDirectory;
			FrameSummary frameSummary = frames.Describe();
			object partySummary = session?.Snapshot();
			var startupSummary = new
			{
				failure = nativeFailure,
				detail = nativeDetail,
				phase = NativePreflight.Phase,
				mono = (Type.GetType("Mono.Runtime") != null),
				clr = Environment.Version.ToString(),
				compiledFieldAccessors = FieldAccess.CompiledCount,
				reflectionFieldAccessors = FieldAccess.FallbackCount,
				plannedHooks = NativePreflight.PlannedHooks,
				equipmentPanel = panel?.EquipmentSnapshot(),
				inventoryEquipment = inventoryGear?.Snapshot()
			};
			object gameplayHistory = trace?.Snapshot();
			LocalSession? localSession2 = session;
			capture = new ReportCapture(heroController, reportsDirectory, frameSummary, partySummary, startupSummary, gameplayHistory, (localSession2 != null && localSession2.Bound) ? (from p in session.Slots
				where session.IsCurrent(p) && (bool)p.Hero
				select p.Hero).ToArray() : null);
			trace?.Record("report", "capture started");
			status = "Capturando informe…";
			loggedCapture = false;
		}
		catch (Exception ex)
		{
			status = ex.Message;
			Logger.LogError(ex);
		}
	}

	private void OpenReports()
	{
		try
		{
			Directory.CreateDirectory(ReportsDirectory);
			Application.OpenURL(new Uri(ReportsDirectory + Path.DirectorySeparatorChar).AbsoluteUri);
		}
		catch (Exception ex)
		{
			status = ReportsDirectory;
			Logger.LogWarning(ex.Message);
		}
	}

	private void OnGUI()
	{
		RefreshDisplay();
		if (resetPointer)
		{
			if (menuCapture != 0 && GUIUtility.hotControl == menuCapture)
			{
				GUIUtility.hotControl = 0;
			}
			menuCapture = 0;
			resetPointer = false;
		}
		if (!display.Drawable)
		{
			return;
		}
		bool flag = !open && (session?.Inventory.EquipmentVisible ?? false);
		if (flag)
		{
			PartyEquipmentBoard? partyEquipmentBoard = inventoryGear;
			if (partyEquipmentBoard == null || !partyEquipmentBoard.Active)
			{
				PartyEquipmentBoard.Cover();
				return;
			}
		}
		bool num = open || (inventoryGear?.Active ?? false);
		bool flag2 = display.AllowLayout(Event.current.type == EventType.Layout);
		if (num && !flag2)
		{
			if (flag)
			{
				PartyEquipmentBoard.Cover();
			}
			return;
		}
		int hotControl = GUIUtility.hotControl;
		bool flag3 = GUI.enabled;
		Matrix4x4 matrix = GUI.matrix;
		try
		{
			GUI.enabled = flag3 && display.Interactive;
			if (!open)
			{
				PartyEquipmentBoard? partyEquipmentBoard2 = inventoryGear;
				if (partyEquipmentBoard2 != null && partyEquipmentBoard2.Active)
				{
					inventoryGear.Draw();
					return;
				}
			}
			if (!open)
			{
				if (titleParty.Draw(menuKey.Value.ToString()))
				{
					SetPanel(value: true);
				}
				hud?.Draw();
				return;
			}
			if (panel != null)
			{
				panel.Draw();
				return;
			}
			if (body == null)
			{
				body = new GUIStyle(GUI.skin.label)
				{
					fontSize = 18,
					wordWrap = true
				};
			}
			if (button == null)
			{
				button = MenuArt.ButtonStyle(GUI.skin.button);
			}
			MenuViewport menuViewport = MenuViewport.Fit(Screen.width, Screen.height, 760.0, 460.0);
			if (!(menuViewport.Scale <= 0.0))
			{
				GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * (float)menuViewport.Scale);
				Rect r = new Rect((float)menuViewport.X, (float)menuViewport.Y, 760f, 460f);
				MenuArt.Panel(r);
				GUILayout.BeginArea(new Rect(r.x + 40f, r.y + 80f, r.width - 80f, r.height - 110f));
				LocalText.LayoutLabel("Silksong 8 Player Mod · 0.145.0-preview147", body);
				LocalText.LayoutLabel(LocalText.UserError(nativeFailure), body);
				LocalText.LayoutLabel(status, body);
				if (MenuArt.Button("Capturar diagnóstico", button))
				{
					BeginCapture();
				}
				if (MenuArt.Button("Abrir informes", button))
				{
					OpenReports();
				}
				if (MenuArt.Button("Cerrar · F8", button))
				{
					SetPanel(value: false);
				}
				GUILayout.EndArea();
			}
		}
		finally
		{
			GUI.matrix = matrix;
			GUI.enabled = flag3;
			if (GUIUtility.hotControl != hotControl || menuCapture == hotControl)
			{
				menuCapture = GUIUtility.hotControl;
			}
		}
	}

	private void UpdateTitleInput()
	{
		GameManager unsafeInstance = GameManager.UnsafeInstance;
		bool title = (bool)unsafeInstance && (unsafeInstance.GameState == GameState.MAIN_MENU || unsafeInstance.GameState == GameState.PAUSED);
		bool neutral = !Input.anyKey && (InputManager.Devices == null || InputManager.Devices.All(PanelNavigationInput.Neutral));
		titleInput.Tick(open, title, display.Interactive, neutral, Time.frameCount);
	}

	private void OpenPrimaryControls(bool controller)
	{
		UIManager ui = UIManager.instance;
		if (!TitlePartyButton.HomeVisible || !ui)
		{
			return;
		}
		SetPanel(value: false);
		if (open)
		{
			return;
		}
		afterTitleRelease = () =>
		{
			if ((bool)ui && TitlePartyButton.HomeVisible)
			{
				if (controller)
				{
					ui.UIGoToControllerMenu();
				}
				else
				{
					ui.UIGoToKeyboardMenu();
				}
			}
		};
	}

	private void ReleaseSession()
	{
		LocalSession old = session;
		PartyPanel oldPanel = panel;
		PartyEquipmentBoard oldGear = inventoryGear;
		session = null;
		panel = null;
		inventoryGear = null;
		hud = null;
		Attempt("liberar el equipo del inventario", () =>
		{
			oldGear?.Closed();
		});
		SyncInventoryGear();
		NativeMenuAudio.Configure(null);
		Attempt("liberar la sesión", () =>
		{
			old?.Dispose();
		});
		Attempt("liberar el editor", () =>
		{
			oldPanel?.Dispose();
		});
	}

	private void OnDisable()
	{
		afterTitleRelease = null;
		titleInput.Dispose();
		trace?.Dispose();
		trace = null;
		SetPanel(value: false, force: true);
		ReleaseSession();
		Attempt("liberar la pausa", fallbackPause.Dispose);
		Attempt("liberar los controles", fallbackInput.Dispose);
	}

	private void OnDestroy()
	{
		OnDisable();
		try
		{
			capture?.Dispose();
		}
		finally
		{
			try
			{
				cursor?.Dispose();
			}
			finally
			{
				try
				{
					MenuArt.Release();
				}
				finally
				{
					NativeRescueVisual.ReleaseAudio();
				}
			}
		}
	}
}
