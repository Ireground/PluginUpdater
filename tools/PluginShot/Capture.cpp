// Plain Win32 window capture, kept apart from JUCE headers.
#define NOMINMAX
#include <windows.h>
#include <vector>

#ifndef PW_RENDERFULLCONTENT
 #define PW_RENDERFULLCONTENT 0x00000002
#endif

bool captureWindow (void* handle, bool fromScreen, std::vector<unsigned char>& bgra, int& w, int& h)
{
    auto hwnd = (HWND) handle;
    RECT rc {};
    if (! GetClientRect (hwnd, &rc)) return false;
    w = rc.right - rc.left;
    h = rc.bottom - rc.top;
    if (w <= 0 || h <= 0) return false;

    HDC src = fromScreen ? GetDC (nullptr) : GetDC (hwnd);
    HDC mem = CreateCompatibleDC (src);
    HBITMAP bmp = CreateCompatibleBitmap (src, w, h);
    HGDIOBJ old = SelectObject (mem, bmp);

    BOOL ok;
    if (fromScreen)
    {
        POINT p { 0, 0 };
        ClientToScreen (hwnd, &p);
        ok = BitBlt (mem, 0, 0, w, h, src, p.x, p.y, SRCCOPY | CAPTUREBLT);
    }
    else
    {
        ok = PrintWindow (hwnd, mem, PW_RENDERFULLCONTENT | PW_CLIENTONLY);
    }

    SelectObject (mem, old);
    BITMAPINFO bi {};
    bi.bmiHeader.biSize = sizeof (BITMAPINFOHEADER);
    bi.bmiHeader.biWidth = w;
    bi.bmiHeader.biHeight = -h;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    bi.bmiHeader.biCompression = BI_RGB;
    bgra.assign ((size_t) w * (size_t) h * 4, 0);
    GetDIBits (mem, bmp, 0, (UINT) h, bgra.data(), &bi, DIB_RGB_COLORS);

    DeleteObject (bmp);
    DeleteDC (mem);
    ReleaseDC (fromScreen ? nullptr : hwnd, src);
    return ok != FALSE;
}
