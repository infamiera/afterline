// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Models;

public sealed class EditorPreferences
{
    public string ProjectsFolder { get; set; } = string.Empty;
    public int ProjectAutosaveMinutes { get; set; } = 5;
    public int? NewProjectBackgroundVersion { get; set; }

    public string Font { get; set; } = "Arial Bold";
    public double FontSize { get; set; } = 18;
    public double LineSpacing { get; set; } = 1;
    public double ChatWidth { get; set; } = 900;
    public string ChatTextAlignment { get; set; } = "Left";
    public bool ShowTimestamps { get; set; }
    public string CanvasBackground { get; set; } = "Transparent";
    public double ChatHorizontalPosition { get; set; }
    public double ChatVerticalPosition { get; set; }

    public string ExportKeybind { get; set; } = "Ctrl+S";
    public string UndoKeybind { get; set; } = "Ctrl+Z";
    public string RedoKeybind { get; set; } = "Ctrl+Shift+Z";
    public string FullscreenKeybind { get; set; } = "F11";
    public string RulerKeybind { get; set; } = "R";

    // Right dock panels the user hid from the Window menu, remembered between sessions.
    public List<string> HiddenDockPanels { get; set; } = new();

    // Tool shortcuts (Photoshop-style single keys).
    public string TypeKeybind { get; set; } = "T";
    public string BrushKeybind { get; set; } = "B";
    public string EraserKeybind { get; set; } = "E";
    public string SelectKeybind { get; set; } = "M";
    public string LassoKeybind { get; set; } = "L";
    public string CropKeybind { get; set; } = "C";

    public bool StrokeEnabled { get; set; }
    public double StrokeWidth { get; set; } = 1;
    public string StrokeColor { get; set; } = "Black";

    public bool ShadowEnabled { get; set; }
    public double ShadowOpacity { get; set; } = 75;
    public double ShadowSoftness { get; set; } = 5;
    public double ShadowX { get; set; } = 2;
    public double ShadowY { get; set; } = 2;
    public string ShadowColor { get; set; } = "Black";

    public string PaintColor { get; set; } = "White";
    public double BrushSize { get; set; } = 5;

    public double ImageBrightness { get; set; }
    public double ImageContrast { get; set; }
    public double ImageSaturation { get; set; }
    public double ImageWarmth { get; set; }
    public double ImageTint { get; set; }
    public double ImageBlur { get; set; }

    public string OutputPreset { get; set; } = "Original";
    public int OutputWidth { get; set; }
    public int OutputHeight { get; set; }
    public bool OutputLockAspect { get; set; } = true;
}

