using InControl;

namespace Local8.Silksong.Native;

internal static class ControllerLabels
{
	private static bool Sony(InputDeviceStyle style)
	{
		if ((uint)(style - 4) <= 5u)
		{
			return true;
		}
		return false;
	}

	internal static string Name(InputControlType control, InputDeviceStyle style)
	{
		bool flag = Sony(style);
		bool flag2 = style == InputDeviceStyle.NintendoSwitch;
		switch (control)
		{
		case InputControlType.Action1:
		{
			string result7;
			if (flag)
			{
				result7 = "Cruz";
			}
			else
			{
				result7 = (flag2 ? "B" : "A");
			}
			return result7;
		}
		case InputControlType.Action2:
		{
			string result4;
			if (flag)
			{
				result4 = "Círculo";
			}
			else
			{
				result4 = (flag2 ? "A" : "B");
			}
			return result4;
		}
		case InputControlType.Action3:
		{
			string result3;
			if (flag)
			{
				result3 = "Cuadrado";
			}
			else
			{
				result3 = (flag2 ? "Y" : "X");
			}
			return result3;
		}
		case InputControlType.Action4:
		{
			string result9;
			if (flag)
			{
				result9 = "Triángulo";
			}
			else
			{
				result9 = (flag2 ? "X" : "Y");
			}
			return result9;
		}
		case InputControlType.LeftBumper:
		{
			string result6;
			if (flag)
			{
				result6 = "L1";
			}
			else
			{
				result6 = (flag2 ? "L" : "LB");
			}
			return result6;
		}
		case InputControlType.RightBumper:
		{
			string result2;
			if (flag)
			{
				result2 = "R1";
			}
			else
			{
				result2 = (flag2 ? "R" : "RB");
			}
			return result2;
		}
		case InputControlType.LeftTrigger:
		{
			string result8;
			if (flag)
			{
				result8 = "L2";
			}
			else
			{
				result8 = (flag2 ? "ZL" : "LT");
			}
			return result8;
		}
		case InputControlType.RightTrigger:
		{
			string result5;
			if (flag)
			{
				result5 = "R2";
			}
			else
			{
				result5 = (flag2 ? "ZR" : "RT");
			}
			return result5;
		}
		case InputControlType.LeftStickButton:
			return flag ? "L3" : "Pulsar palanca izq.";
		case InputControlType.RightStickButton:
			return flag ? "R3" : "Pulsar palanca der.";
		case InputControlType.DPadUp:
			return "Cruceta arriba";
		case InputControlType.DPadDown:
			return "Cruceta abajo";
		case InputControlType.DPadLeft:
			return "Cruceta izq.";
		case InputControlType.DPadRight:
			return "Cruceta der.";
		case InputControlType.LeftStickUp:
			return "Palanca izq. arriba";
		case InputControlType.LeftStickDown:
			return "Palanca izq. abajo";
		case InputControlType.LeftStickLeft:
			return "Palanca izq. izquierda";
		case InputControlType.LeftStickRight:
			return "Palanca izq. derecha";
		case InputControlType.RightStickUp:
			return "Palanca der. arriba";
		case InputControlType.RightStickDown:
			return "Palanca der. abajo";
		case InputControlType.RightStickLeft:
			return "Palanca der. izquierda";
		case InputControlType.RightStickRight:
			return "Palanca der. derecha";
		case InputControlType.Start:
		{
			bool flag3 = (uint)(style - 6) <= 1u;
			string result;
			if (flag3)
			{
				result = "Options";
			}
			else if (flag)
			{
				result = "Start";
			}
			else
			{
				result = (flag2 ? "+" : "Menú");
			}
			return result;
		}
		case InputControlType.Back:
		case InputControlType.Select:
			return style switch
			{
				InputDeviceStyle.PlayStation4 => "Share", 
				InputDeviceStyle.PlayStation5 => "Create", 
				_ => flag ? "Select" : (flag2 ? "−" : "Vista"), 
			};
		case InputControlType.Options:
			return "Options";
		case InputControlType.Share:
			return "Share";
		case InputControlType.TouchPadButton:
			return "Panel táctil";
		case InputControlType.Plus:
			return "+";
		case InputControlType.Minus:
			return "−";
		default:
			return control.ToString();
		}
	}

	internal static string MenuHelp(InputDeviceStyle style, bool slider)
	{
		if (Sony(style))
		{
			if (!slider)
			{
				return "Cruceta / palanca: elegir  ·  Cruz: confirmar  ·  Círculo: volver  ·  L1 / R1: pestañas";
			}
			return "Izq. / dcha.: ajustar  ·  Arriba / abajo: elegir  ·  Círculo: volver  ·  L1 / R1: pestañas";
		}
		if (style == InputDeviceStyle.NintendoSwitch)
		{
			if (!slider)
			{
				return "Cruceta / palanca: elegir  ·  B: confirmar  ·  A: volver  ·  L / R: pestañas";
			}
			return "Izq. / dcha.: ajustar  ·  Arriba / abajo: elegir  ·  A: volver  ·  L / R: pestañas";
		}
		if (!slider)
		{
			return "Cruceta / palanca: elegir  ·  A: confirmar  ·  B: volver  ·  LB / RB: pestañas";
		}
		return "Izq. / dcha.: ajustar  ·  Arriba / abajo: elegir  ·  B: volver  ·  LB / RB: pestañas";
	}
}
