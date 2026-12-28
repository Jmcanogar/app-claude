"""Icono junto al reloj, para que la app siga funcionando con la ventana cerrada."""
import ctypes
import threading
from ctypes import wintypes

user32 = ctypes.WinDLL("user32", use_last_error=True)
shell32 = ctypes.WinDLL("shell32")
LRESULT = ctypes.c_ssize_t
WNDPROC = ctypes.WINFUNCTYPE(LRESULT, wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
user32.DefWindowProcW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
user32.DefWindowProcW.restype = LRESULT
user32.CreateWindowExW.argtypes = [wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD] + [
    ctypes.c_int] * 4 + [wintypes.HWND, wintypes.HMENU, wintypes.HINSTANCE, wintypes.LPVOID]
user32.CreateWindowExW.restype = wintypes.HWND
user32.FindWindowW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR]
user32.FindWindowW.restype = wintypes.HWND
user32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
user32.LoadImageW.argtypes = [wintypes.HINSTANCE, wintypes.LPCWSTR, wintypes.UINT, ctypes.c_int, ctypes.c_int,
                              wintypes.UINT]
user32.LoadImageW.restype = wintypes.HANDLE
user32.CreatePopupMenu.restype = wintypes.HMENU
user32.AppendMenuW.argtypes = [wintypes.HMENU, wintypes.UINT, ctypes.c_size_t, wintypes.LPCWSTR]
user32.TrackPopupMenu.argtypes = [wintypes.HMENU, wintypes.UINT, ctypes.c_int, ctypes.c_int, ctypes.c_int,
                                  wintypes.HWND, wintypes.LPVOID]
user32.DestroyMenu.argtypes = [wintypes.HMENU]
user32.SetTimer.argtypes = [wintypes.HWND, ctypes.c_size_t, wintypes.UINT, wintypes.LPVOID]
user32.KillTimer.argtypes = [wintypes.HWND, ctypes.c_size_t]
user32.SetForegroundWindow.argtypes = [wintypes.HWND]

CLASS_NAME = "SoundboardBandeja"
WM_ICON, WM_SHOW, WM_EXIT, WM_BALLOON = 0x8001, 0x8002, 0x8003, 0x8004
NIM_ADD, NIM_MODIFY, NIM_DELETE = 0, 1, 2
NIF_MESSAGE, NIF_ICON, NIF_TIP, NIF_INFO = 1, 2, 4, 16


class WndClass(ctypes.Structure):
    _fields_ = [("style", wintypes.UINT), ("proc", WNDPROC), ("extra1", ctypes.c_int), ("extra2", ctypes.c_int),
                ("instance", wintypes.HINSTANCE), ("icon", wintypes.HICON), ("cursor", wintypes.HANDLE),
                ("brush", wintypes.HBRUSH), ("menu", wintypes.LPCWSTR), ("name", wintypes.LPCWSTR)]


class IconData(ctypes.Structure):
    _fields_ = [("size", wintypes.DWORD), ("hwnd", wintypes.HWND), ("id", wintypes.UINT), ("flags", wintypes.UINT),
                ("message", wintypes.UINT), ("icon", wintypes.HICON), ("tip", wintypes.WCHAR * 128),
                ("state", wintypes.DWORD), ("mask", wintypes.DWORD), ("info", wintypes.WCHAR * 256),
                ("version", wintypes.UINT), ("title", wintypes.WCHAR * 64), ("info_flags", wintypes.DWORD),
                ("guid", ctypes.c_byte * 16), ("balloon_icon", wintypes.HICON)]


def wake_running():
    """Pide a la app que ya está abierta que enseñe su ventana."""
    hwnd = user32.FindWindowW(CLASS_NAME, None)
    if not hwnd:
        return False
    user32.AllowSetForegroundWindow(-1)
    return bool(user32.PostMessageW(hwnd, WM_SHOW, 0, 0))


class Tray(threading.Thread):
    """Llama a on_show, on_stop u on_exit desde su propio hilo."""

    def __init__(self, icon, on_show, on_stop, on_exit):
        super().__init__(daemon=True)
        self.icon_path = str(icon)
        self.on_show = on_show
        self.menu = {1: ("Abrir", on_show), 2: ("Parar todos los sonidos", on_stop), 3: ("Salir", on_exit)}
        self.hwnd = None
        self.ok = False
        self.created = threading.Event()

    def start(self):
        super().start()
        self.created.wait(3)
        return self.ok

    def balloon(self):
        user32.PostMessageW(self.hwnd, WM_BALLOON, 0, 0)

    def close(self):
        if self.ok:
            shell32.Shell_NotifyIconW(NIM_DELETE, ctypes.byref(self.data))

    def _add(self):
        return bool(shell32.Shell_NotifyIconW(NIM_ADD, ctypes.byref(self.data)))

    def run(self):
        try:
            self.proc = WNDPROC(self._message)  # se guarda para que Python no lo borre
            user32.RegisterClassW(ctypes.byref(WndClass(proc=self.proc, name=CLASS_NAME)))
            self.restarted = user32.RegisterWindowMessageW("TaskbarCreated")
            self.hwnd = user32.CreateWindowExW(0, CLASS_NAME, CLASS_NAME, 0, 0, 0, 0, 0, None, None, None, None)
            icon = user32.LoadImageW(None, self.icon_path, 1, user32.GetSystemMetrics(49),
                                     user32.GetSystemMetrics(50), 0x10)
            self.data = IconData(size=ctypes.sizeof(IconData), hwnd=self.hwnd, id=1, message=WM_ICON, icon=icon,
                                 flags=NIF_MESSAGE | NIF_ICON | NIF_TIP, tip="Soundboard")
            self.ok = bool(self.hwnd)
            if self.ok and not self._add():  # al encender el PC la barra de tareas puede no estar lista
                user32.SetTimer(self.hwnd, 1, 2000, None)
        finally:
            self.created.set()
        message = wintypes.MSG()
        while user32.GetMessageW(ctypes.byref(message), None, 0, 0) > 0:
            user32.TranslateMessage(ctypes.byref(message))
            user32.DispatchMessageW(ctypes.byref(message))

    def _message(self, hwnd, message, wparam, lparam):
        if message == WM_ICON:
            if lparam == 0x0202:  # clic izquierdo
                self.on_show()
            elif lparam == 0x0205:  # clic derecho
                self._popup()
        elif message == WM_SHOW:
            self.on_show()
        elif message == WM_EXIT:
            self.menu[3][1]()
        elif message == WM_BALLOON:
            data = IconData.from_buffer_copy(self.data)
            data.flags, data.info_flags = NIF_INFO, 0
            data.title = "La soundboard sigue abierta"
            data.info = "Tus teclas y tu micro siguen funcionando. Para cerrarla del todo: clic derecho aquí > Salir."
            shell32.Shell_NotifyIconW(NIM_MODIFY, ctypes.byref(data))
        elif message == 0x0113:  # reintento del temporizador
            if self._add():
                user32.KillTimer(hwnd, 1)
        elif message == self.restarted:  # el Explorador se ha reiniciado y ha perdido el icono
            self._add()
        else:
            return user32.DefWindowProcW(hwnd, message, wparam, lparam)
        return 0

    def _popup(self):
        menu = user32.CreatePopupMenu()
        for ident, (text, _) in self.menu.items():
            user32.AppendMenuW(menu, 0, ident, text)
        point = wintypes.POINT()
        user32.GetCursorPos(ctypes.byref(point))
        user32.SetForegroundWindow(self.hwnd)  # sin esto el menú no se cierra al pulsar fuera
        chosen = user32.TrackPopupMenu(menu, 0x0100 | 0x0020, point.x, point.y, 0, self.hwnd, None)
        user32.DestroyMenu(menu)
        if chosen:
            self.menu[chosen][1]()
