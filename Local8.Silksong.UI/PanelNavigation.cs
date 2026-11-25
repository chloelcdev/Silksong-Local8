using InControl;
using Local8.Silksong.Core;
using Local8.Silksong.Native;
using UnityEngine;

namespace Local8.Silksong.UI;

internal sealed class PanelNavigation
{
	internal static PanelNavigation? Current;

	private readonly MenuFocus focus = new MenuFocus();

	private readonly PanelNavigationInput input = new PanelNavigationInput();

	private int x;

	private int y;

	private int cycle;

	private int page;

	private int adjust;

	private int view = int.MinValue;

	private bool submit;

	private bool cancel;

	private bool repaint;

	private bool reveal;

	private bool visible;

	private bool controller;

	private float scale = 1f;

	private float manualScroll;

	private MenuBounds viewport;

	private string preferred = "";

	private string hovered = "";

	private string hoverCandidate = "";

	private Vector2 pointer;

	private bool hasPointer;

	private bool pointerMoved;

	internal bool ScrollArea;

	internal Vector2 HelpAnchor
	{
		get
		{
			if (!visible)
			{
				return Event.current.mousePosition;
			}
			return new Vector2((float)focus.Selected.Bounds.X, (float)(focus.Selected.Bounds.Y + focus.Selected.Bounds.Height));
		}
	}

	internal string Help { get; private set; } = "";

	internal bool Visible => visible;

	internal string Hint
	{
		get
		{
			if (!controller)
			{
				if (focus.Selected.Kind != MenuControlKind.Slider)
				{
					return "Flechas: elegir  ·  Intro: confirmar  ·  Tab: siguiente  ·  Esc: volver";
				}
				return "Izq. / dcha.: ajustar  ·  Arriba / abajo: elegir  ·  Tab: siguiente  ·  Esc: volver";
			}
			return ControllerLabels.MenuHelp(input.Owner?.DeviceStyle ?? InputDeviceStyle.Unknown, focus.Selected.Kind == MenuControlKind.Slider);
		}
	}

	internal void HelpFor(string id, string description)
	{
		if (visible && focus.Id == id)
		{
			Help = description;
		}
	}

	internal void Poll(bool capture)
	{
		PanelCommand panelCommand = input.Tick(Application.isFocused, capture, Time.unscaledTime, Time.unscaledDeltaTime);
		if (capture || !Application.isFocused)
		{
			ClearCommands();
		}
		else if (panelCommand.Any)
		{
			visible = (controller = true);
			x = panelCommand.X;
			y = panelCommand.Y;
			submit |= panelCommand.Submit;
			cancel |= panelCommand.Cancel;
			page = panelCommand.Page;
			manualScroll += panelCommand.Scroll;
		}
	}

	internal bool Key(Event e, bool typing, bool capture)
	{
		if ((e.type != EventType.KeyDown) | capture)
		{
			return false;
		}
		if (e.keyCode == KeyCode.Tab)
		{
			cycle = ((!e.shift) ? 1 : (-1));
			controller = false;
			visible = true;
			GUI.FocusControl(null);
			return true;
		}
		if (typing)
		{
			return false;
		}
		switch (e.keyCode)
		{
		case KeyCode.LeftArrow:
			x = -1;
			break;
		case KeyCode.RightArrow:
			x = 1;
			break;
		case KeyCode.UpArrow:
			y = -1;
			break;
		case KeyCode.DownArrow:
			y = 1;
			break;
		case KeyCode.Return:
		case KeyCode.KeypadEnter:
			submit = true;
			break;
		case KeyCode.PageUp:
			manualScroll -= 350f;
			break;
		case KeyCode.PageDown:
			manualScroll += 350f;
			break;
		default:
			return false;
		}
		controller = false;
		visible = true;
		return true;
	}

	internal void Begin(int signature, string initial, float scale)
	{
		Help = "";
		this.scale = scale;
		repaint = Event.current.type == EventType.Repaint;
		ScrollArea = false;
		adjust = 0;
		if (repaint)
		{
			pointerMoved = hasPointer && pointer != Event.current.mousePosition;
			pointer = Event.current.mousePosition;
			hasPointer = true;
			if (pointerMoved)
			{
				visible = (controller = false);
			}
			hoverCandidate = "";
		}
		if (signature != view)
		{
			view = signature;
			focus.Clear();
			ClearCommands();
			viewport = default;
		}
		if (Event.current.type == EventType.MouseMove || Event.current.type == EventType.MouseDown || Event.current.type == EventType.ScrollWheel)
		{
			visible = false;
		}
		if (!repaint)
		{
			return;
		}
		focus.Begin((preferred.Length > 0) ? preferred : initial);
		preferred = "";
		string id = focus.Id;
		if (cycle != 0)
		{
			GUI.FocusControl(null);
			reveal = focus.Cycle(cycle < 0);
			cycle = 0;
		}
		else if (x != 0 || y != 0)
		{
			GUI.FocusControl(null);
			if (x != 0 && focus.Selected.Kind == MenuControlKind.Slider)
			{
				adjust = x;
			}
			else
			{
				reveal = focus.Move(x, y);
			}
			x = (y = 0);
		}
		if (id.Length > 0 && focus.Id != id)
		{
			NativeMenuAudio.Play(MenuSound.Select);
		}
	}

	internal bool TakeCancel()
	{
		if (Event.current.type != EventType.Repaint || !cancel)
		{
			return false;
		}
		cancel = false;
		return true;
	}

	internal int TakePage()
	{
		if (Event.current.type != EventType.Repaint)
		{
			return 0;
		}
		int result = page;
		page = 0;
		return result;
	}

	internal void Prefer(string id)
	{
		preferred = id;
	}

	internal void Register(string id, Rect rect, MenuControlKind kind = MenuControlKind.Button)
	{
		if (repaint && GUI.enabled)
		{
			focus.Add(id, Bounds(rect), kind, ScrollArea);
		}
	}

	internal bool Activate(string id)
	{
		if (!repaint || !GUI.enabled || !submit || focus.Id != id)
		{
			return false;
		}
		submit = false;
		GUI.FocusControl(null);
		return true;
	}

	internal int Adjustment(string id)
	{
		if (!repaint || !GUI.enabled || focus.Id != id)
		{
			return 0;
		}
		int result = adjust;
		adjust = 0;
		return result;
	}

	internal void Mouse(string id)
	{
		focus.Select(id);
		visible = (controller = false);
	}

	internal void Hover(string id, Rect rect)
	{
		if (GUI.enabled && rect.Contains(Event.current.mousePosition))
		{
			if (repaint)
			{
				hoverCandidate = id;
			}
			if ((Event.current.type == EventType.MouseMove || (repaint && pointerMoved)) && !(hovered == id))
			{
				hovered = id;
				NativeMenuAudio.Play(MenuSound.Select);
			}
		}
	}

	internal void Mark(string id, Rect rect)
	{
		if (visible && GUI.enabled && focus.Id == id)
		{
			MenuArt.Focus(rect);
		}
	}

	internal void ApplyScroll(ref Vector2 scroll)
	{
		if (repaint)
		{
			double num = ((reveal && focus.Selected.Scroll) ? MenuFocus.Reveal(focus.Selected.Bounds, viewport) : 0.0);
			reveal = false;
			scroll.y = Mathf.Max(0f, scroll.y + (float)num + manualScroll);
			manualScroll = 0f;
		}
	}

	internal void SetViewport(Rect rect)
	{
		if (repaint)
		{
			viewport = Bounds(rect);
		}
	}

	private MenuBounds Bounds(Rect r)
	{
		Vector2 vector = GUIUtility.GUIToScreenPoint(new Vector2(r.x, r.y));
		Vector2 vector2 = GUIUtility.GUIToScreenPoint(new Vector2(r.xMax, r.yMax));
		return new MenuBounds(vector.x / scale, vector.y / scale, (vector2.x - vector.x) / scale, (vector2.y - vector.y) / scale);
	}

	internal void End()
	{
		if (repaint)
		{
			focus.Commit();
			submit = false;
			adjust = 0;
			hovered = hoverCandidate;
		}
	}

	private void ClearCommands()
	{
		x = (y = (cycle = (page = (adjust = 0))));
		submit = (cancel = false);
		manualScroll = 0f;
		reveal = false;
	}

	internal void DisplayChanged()
	{
		if (focus.Id.Length > 0)
		{
			preferred = focus.Id;
		}
		focus.Clear();
		ClearCommands();
		input.Reset();
		viewport = default;
		hovered = (hoverCandidate = "");
		hasPointer = (pointerMoved = false);
	}

	internal void Closed()
	{
		ClearCommands();
		focus.Clear();
		input.Reset();
		view = int.MinValue;
		visible = (controller = false);
		ScrollArea = false;
		viewport = default;
		preferred = (hovered = (hoverCandidate = ""));
		pointer = default;
		hasPointer = (pointerMoved = false);
	}
}
