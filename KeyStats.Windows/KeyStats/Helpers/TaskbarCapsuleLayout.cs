using System;

namespace KeyStats.Helpers;

/// <summary>
/// Pure geometry helpers for taskbar battery capsule fitting and hit-testing.
/// </summary>
public static class TaskbarCapsuleLayout
{
    public static int FitCapsules(int first, int end, int cell, int gap, int count)
    {
        if (count <= 0 || cell <= 0 || gap < 0 || end <= first) return 0;
        int stride = cell + gap;
        if (stride <= 0) return 0;
        int slots = (end - first - gap) / stride;
        return slots > 0 ? Math.Min(count, slots) : 0;
    }

    public static int HitTest(int x, int y, int visibleCount, int cellW, int cellH, int gap, bool vertical)
    {
        if (visibleCount <= 0 || cellW <= 0 || cellH <= 0 || x < 0 || y < 0) return -1;
        int stride = (vertical ? cellH : cellW) + gap;
        if (stride <= 0) return -1;

        if (vertical)
        {
            if (x >= cellW) return -1;
            int idx = y / stride;
            int rem = y % stride;
            if (idx < 0 || idx >= visibleCount || rem >= cellH) return -1;
            return idx;
        }

        if (y >= cellH) return -1;
        int hIdx = x / stride;
        int hRem = x % stride;
        if (hIdx < 0 || hIdx >= visibleCount || hRem >= cellW) return -1;
        return hIdx;
    }
}
