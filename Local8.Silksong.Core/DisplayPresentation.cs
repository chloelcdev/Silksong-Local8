namespace Local8.Silksong.Core;

internal sealed class DisplayPresentation
{
	private int width;

	private int height;

	private int mode;

	private int paintedFrame;

	private bool initialized;

	private bool focused;

	private bool paused;

	private bool layout;

	private bool painted;

	internal bool Drawable
	{
		get
		{
			if (width > 0 && height > 0)
			{
				return !paused;
			}
			return false;
		}
	}

	internal bool Interactive
	{
		get
		{
			if (Drawable)
			{
				return focused;
			}
			return false;
		}
	}

	internal bool Observe(int newWidth, int newHeight, int newMode, bool newFocus, bool newPause)
	{
		if (initialized && width == newWidth && height == newHeight && mode == newMode && focused == newFocus && paused == newPause)
		{
			return false;
		}
		initialized = true;
		width = newWidth;
		height = newHeight;
		mode = newMode;
		focused = newFocus;
		paused = newPause;
		layout = (painted = false);
		return true;
	}

	internal bool AllowLayout(bool isLayout)
	{
		if (!Drawable)
		{
			return false;
		}
		if (isLayout)
		{
			layout = true;
		}
		return layout;
	}

	internal bool HudPaintedRecently(int frame)
	{
		if (Drawable && painted)
		{
			if (paintedFrame != frame)
			{
				return paintedFrame + 1 == frame;
			}
			return true;
		}
		return false;
	}

	internal void HudPainted(int frame)
	{
		painted = Drawable;
		paintedFrame = frame;
	}

	internal void ResetHud()
	{
		painted = false;
	}
}
