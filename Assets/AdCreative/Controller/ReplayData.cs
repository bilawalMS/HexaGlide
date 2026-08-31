using System;
using System.Collections.Generic;

[Serializable]
public class ReplayData
{
    public int targetFrameRate = 60;
    public int totalFrames;
    public List<MouseFrame> frames = new List<MouseFrame>();
}

[Serializable]
public class MouseFrame
{
    public float x;
    public float y;
    public bool pressed; // GetMouseButton(0) — held state, drives cursor visual
    public bool down;    // GetMouseButtonDown(0) — one-frame event, drives game clicks
}
