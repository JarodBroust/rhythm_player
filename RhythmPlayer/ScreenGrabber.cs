namespace RhythmPlayer;

/// <summary>Copie rapide d'un rectangle de l'écran dans une DIB 32 bits (BGRA, lignes de haut en bas).</summary>
internal sealed unsafe class ScreenGrabber : IDisposable
{
    private readonly IntPtr _screenDc, _memDc, _bitmap, _old;
    private readonly byte* _bits;
    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;

    public ScreenGrabber(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _screenDc = Native.GetDC(IntPtr.Zero);
        _memDc = Native.CreateCompatibleDC(_screenDc);
        var bmi = new Native.BITMAPINFOHEADER
        {
            biSize = sizeof(Native.BITMAPINFOHEADER),
            biWidth = Width,
            biHeight = -Height, // négatif = de haut en bas
            biPlanes = 1,
            biBitCount = 32
        };
        _bitmap = Native.CreateDIBSection(_screenDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        if (_bitmap == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection a échoué");
        _bits = (byte*)bits;
        _old = Native.SelectObject(_memDc, _bitmap);
    }

    /// <summary>Capture le rectangle (x, y, Width, Height) de l'écran virtuel.</summary>
    public byte* Grab(int x, int y)
    {
        Native.BitBlt(_memDc, 0, 0, Width, Height, _screenDc, x, y, Native.SRCCOPY);
        Native.GdiFlush();
        return _bits;
    }

    public byte* Bits => _bits;

    public void Dispose()
    {
        Native.SelectObject(_memDc, _old);
        Native.DeleteObject(_bitmap);
        Native.DeleteDC(_memDc);
        Native.ReleaseDC(IntPtr.Zero, _screenDc);
    }
}
