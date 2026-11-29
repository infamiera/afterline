// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// The program folder is where Afterline.exe sits. The program files themselves live in its "app" subfolder.
internal static class AppFolder
{
    internal static string Root => Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } folder ? folder : AppContext.BaseDirectory;
}
