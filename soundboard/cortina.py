"""Tapa la ventana con una imagen de sí misma mientras cambia por debajo, para que no se vea a medio dibujar."""
import ctypes
from ctypes import byref, c_int, c_void_p, wintypes
from time import monotonic

TURNS = 3

user32, gdi32 = ctypes.WinDLL("user32"), ctypes.WinDLL("gdi32")
for library, name, result, arguments in (
        (user32, "GetAncestor", c_void_p, (c_void_p, wintypes.UINT)),
        (user32, "GetWindow", c_void_p, (c_void_p, wintypes.UINT)),
        (user32, "GetDC", c_void_p, (c_void_p,)),
        (user32, "ReleaseDC", c_int, (c_void_p, c_void_p)),
        (user32, "GetClientRect", c_int, (c_void_p, c_void_p)),
        (user32, "ClientToScreen", c_int, (c_void_p, c_void_p)),
        (user32, "PrintWindow", c_int, (c_void_p, c_void_p, wintypes.UINT)),
        (user32, "CreateWindowExW", c_void_p, (wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD, c_int, c_int,
                                              c_int, c_int, c_void_p, c_void_p, c_void_p, c_void_p)),
        (user32, "SendMessageW", c_void_p, (c_void_p, wintypes.UINT, c_void_p, c_void_p)),
        (user32, "SetWindowPos", c_int, (c_void_p, c_void_p, c_int, c_int, c_int, c_int, wintypes.UINT)),
        (user32, "IsWindowVisible", c_int, (c_void_p,)),
        (user32, "UpdateWindow", c_int, (c_void_p,)),
        (user32, "DestroyWindow", c_int, (c_void_p,)),
        (gdi32, "CreateCompatibleDC", c_void_p, (c_void_p,)),
        (gdi32, "CreateCompatibleBitmap", c_void_p, (c_void_p, c_int, c_int)),
        (gdi32, "SelectObject", c_void_p, (c_void_p, c_void_p)),
        (gdi32, "DeleteDC", c_int, (c_void_p,)),
        (gdi32, "DeleteObject", c_int, (c_void_p,))):
    function = getattr(library, name)
    function.restype, function.argtypes = result, arguments


class Curtain:
    def __init__(self, window):
        self.window = window
        self.cover = self.bitmap = self.timer = self.limit = None

    def drop(self):
        """Se queda puesta hasta que la ventana ha terminado de dibujarse."""
        window = self.window
        if self.timer:
            window.after_cancel(self.timer)
            self.timer = None
        if not self.cover and window.state() not in ("withdrawn", "iconic"):
            self._cover(user32.GetAncestor(window.winfo_id(), 2))
        if self.cover:
            # lo pendiente de dibujar va antes que lo que se deja para cuando no haya nada que hacer
            self._wait(TURNS)
            if not self.limit:
                self.limit = window.after(700, self.lift)  # pase lo que pase, no se queda puesta

    def _wait(self, turns):
        self.timer = self.window.after(12, self._idle, turns, monotonic())

    def _idle(self, turns, asked):
        self.timer = self.window.after_idle(self._rested, turns, asked)

    def _rested(self, turns, asked):
        """Unas piezas hacen que se redibujen otras: hay que ver la app tranquila varias veces seguidas."""
        if monotonic() - asked > 0.06:
            self._wait(TURNS)
        elif turns > 1:
            self._wait(turns - 1)
        else:
            self.lift()

    def _cover(self, owner):
        area, corner = wintypes.RECT(), wintypes.POINT()
        user32.GetClientRect(owner, byref(area))
        user32.ClientToScreen(owner, byref(corner))
        if area.right < 1 or area.bottom < 1:
            return
        screen = user32.GetDC(None)
        memory = gdi32.CreateCompatibleDC(screen)
        self.bitmap = gdi32.CreateCompatibleBitmap(screen, area.right, area.bottom)
        before = gdi32.SelectObject(memory, self.bitmap)
        done = user32.PrintWindow(owner, memory, 3)  # solo el interior, y aunque otra ventana lo tape
        gdi32.SelectObject(memory, before)
        gdi32.DeleteDC(memory)
        user32.ReleaseDC(None, screen)
        if done:
            # sin activarse, sin salir en la barra de tareas y dejando pasar los clics
            self.cover = user32.CreateWindowExW(0x08000080, "STATIC", None, 0x8000000E, corner.x, corner.y,
                                                area.right, area.bottom, owner, None, None, None)
        if not self.cover:
            self.lift()
            return
        user32.SendMessageW(self.cover, 0x0172, None, self.bitmap)
        # justo encima de la app: si hay otra ventana delante, sigue delante
        user32.SetWindowPos(self.cover, user32.GetWindow(owner, 3), corner.x, corner.y, area.right, area.bottom, 0x0050)
        if not user32.IsWindowVisible(self.cover):  # la de delante se ha cerrado justo ahora: Windows dice que sí, pero no la enseña
            user32.SetWindowPos(self.cover, None, corner.x, corner.y, area.right, area.bottom, 0x0050)
        user32.UpdateWindow(self.cover)

    def lift(self):
        for timer in (self.timer, self.limit):
            if timer:
                self.window.after_cancel(timer)
        self.timer = self.limit = None
        if self.cover:
            user32.DestroyWindow(self.cover)
        if self.bitmap:
            gdi32.DeleteObject(self.bitmap)
        self.cover = self.bitmap = None
