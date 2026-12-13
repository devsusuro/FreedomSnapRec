namespace FreedomSnapRec;
// Pure policies used by the picker; no global input logging or cursor clipping.
internal static class CapturePointerPolicy
{
    internal static bool NeedsWarp(bool keyboardPending,bool lockX,bool lockY,bool arrowsHeld)=>!arrowsHeld&&(keyboardPending||lockX||lockY);
    internal static bool AcceptSample(long sampleTime,long previousSample,long lastWarp,bool button)=>sampleTime>lastWarp&&(button||sampleTime>=previousSample);
    internal static Point Move(Point pointer,Point oldPhysical,Point physical,Rectangle bounds,bool lockX,bool lockY)
    {
        long x=lockX?pointer.X:(long)pointer.X+physical.X-oldPhysical.X,y=lockY?pointer.Y:(long)pointer.Y+physical.Y-oldPhysical.Y;
        return new((int)Math.Clamp(x,bounds.Left,bounds.Right-1),(int)Math.Clamp(y,bounds.Top,bounds.Bottom-1));
    }
}
