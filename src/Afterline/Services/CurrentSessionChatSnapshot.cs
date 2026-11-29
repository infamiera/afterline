// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using Afterline.Models;

namespace Afterline.Services;

internal sealed record CurrentSessionChatSnapshot(
    IReadOnlyList<string> Lines,
    IReadOnlyDictionary<int, ChatColorLineRecord> Colors);
