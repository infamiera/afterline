// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// The program folder is where Afterline.exe and Afterline Studio.exe sit.
internal static class AppFolder
{
    // Tests point this at a disposable folder; it is always null in normal use.
    internal static string? TestRoot;
    internal static string Root => TestRoot ?? (Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } folder ? folder : AppContext.BaseDirectory);
}
