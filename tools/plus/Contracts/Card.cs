// SPDX-License-Identifier: GPL-3.0-only
// Adapted for standalone use on 2026-12-15 from MoscoGame 7412e6e.
namespace MoscoGame.Core;

public sealed class Card
{
    public string Id { get; set; } = "";
    public string Game { get; set; } = "";
    public string Prompt { get; set; } = "";
    public string Answer { get; set; } = "";
    public List<string> Forbidden { get; set; } = [];
    public List<string> Frames { get; set; } = [];
    public List<string> Variants { get; set; } = [];
    public string Explanation { get; set; } = "";
}
