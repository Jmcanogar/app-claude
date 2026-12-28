"""Motor de audio: micro + memes -> cable virtual (Discord), y memes -> tus cascos."""
import ctypes
import shutil
import subprocess
import threading
from collections import deque
from ctypes import wintypes
from pathlib import Path
from time import monotonic

import numpy as np
import sounddevice as sd
import soundfile as sf
import soxr

from salida import PrivateOutput

SR = 48000
BLOCK = 480                # 10 ms
MIC_TARGET = BLOCK * 3     # colchón del micro: 30 ms
MIC_MAX = BLOCK * 10       # si se acumula más de 100 ms, se recorta
EXTENSIONS = {".wav", ".mp3", ".ogg", ".flac", ".m4a", ".aac", ".opus", ".webm", ".mp4"}
GATE_OFF = -70             # dB: con el filtro al mínimo, el micro no se corta nunca
GATE_DELAY = 3             # bloques de adelanto, para no comerse el inicio de las palabras
VOICE_MIN = 0.5            # probabilidad de voz (RNNoise) a partir de la que se abre
GATE_HOLD = 30             # bloques (300 ms) que sigue abierto al callarte
SHOUT_BLOCKS = 12          # un grito o una voz rara dura: se mira en 120 ms; una tecla, mucho menos
SHOUT_FULL = 9             # cuántos de esos bloques tienen que sonar fuerte
SHOUT_TONE = 4             # con un tono claro, como el de la voz, bastan 40 ms
SHOUT_OVER = 6             # dB por encima del filtro de ruido
SHOUT_HOLD = 15            # bloques que sigue pasando al acabar
SHOUT_LOST = 0.4           # si de la voz queda menos de esto, RNNoise la está borrando
STEADY = 800               # bloques (8 s): lo que suena igual todo ese rato es ruido, como una aspiradora
CLEAN_DELAY = 960          # muestras que RNNoise retrasa la voz
MAX_COPIES = 40            # del mismo sonido a la vez
FADE = 1920                # 40 ms
LIMIT = 0.9                # tope de los sonidos juntos
CLEAN = 2.0                # hasta este volumen un sonido no se satura; tus cascos no pasan de aquí
VIRTUAL = ("cable", "voicemeeter", "vb-audio")
EARS = ("auricular", "cascos", "headphone", "headset", "earphone", "altavoces", "speaker")


def load_sound(path, trim=None):
    """El sonido listo para sonar: recortado, si hace falta, y con el volumen igualado."""
    return level(cut(read_sound(path), trim))


def cut(mono, trim):
    """Se queda con el trozo de trim, (inicio, final) en segundos. El archivo no se toca."""
    if not trim:
        return mono
    start, end = int(trim[0] * SR), min(len(mono), int(trim[1] * SR))
    if end - start < SR // 20:  # el archivo ya no es el que se recortó
        return mono
    piece = mono[start:end].copy()
    edge = SR // 200  # 5 ms suaves en cada corte, para que no suene un chasquido
    if start:
        piece[:edge] *= np.linspace(0, 1, edge, dtype=np.float32)
    if end < len(mono):
        piece[-edge:] *= np.linspace(1, 0, edge, dtype=np.float32)
    return piece


def sounding(mono):
    """(inicio, final) en segundos de la parte que se oye, sin los silencios de los lados."""
    size = SR // 100
    blocks = np.abs(mono[:len(mono) // size * size]).reshape(-1, size).max(axis=1)
    if not len(blocks) or not blocks.max():
        return 0.0, len(mono) / SR
    loud = np.flatnonzero(blocks > blocks.max() * 0.02)
    return max(0, loud[0] - 2) / 100, min(len(mono) / SR, (loud[-1] + 6) / 100)


def outline(mono, columns):
    """Altura de la onda, de 0 a 1, en cada columna del dibujo."""
    edges = np.linspace(0, len(mono), columns + 1).astype(int)[:-1]
    heights = np.maximum.reduceat(np.abs(mono), np.minimum(edges, len(mono) - 1))
    return heights / max(float(heights.max()), 1e-6)


def read_sound(path):
    """El archivo entero, en mono y a 48 kHz."""
    try:
        data, sr = sf.read(str(path), dtype="float32", always_2d=True)
        mono = data.mean(axis=1)
        if sr != SR:
            mono = soxr.resample(mono, sr, SR)
    except Exception:
        ffmpeg = shutil.which("ffmpeg")
        if not ffmpeg:
            raise RuntimeError("formato no soportado (usa mp3 o wav)")
        result = subprocess.run(
            [ffmpeg, "-v", "error", "-nostdin", "-i", str(path),
             "-vn", "-ac", "1", "-ar", str(SR), "-f", "f32le", "-"],
            capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW)
        mono = np.frombuffer(result.stdout, dtype=np.float32)
    if len(mono) == 0:
        raise RuntimeError("el archivo no tiene audio")
    return mono


def level(mono):
    peak = float(np.abs(mono).max())
    rms = float(np.sqrt(np.mean(mono ** 2)))
    if peak < 1e-5:
        raise RuntimeError("el archivo está en silencio")
    return (mono * min(0.16 / rms, 0.95 / peak)).astype(np.float32)


def is_virtual(name):
    return any(word in name.lower() for word in VIRTUAL)


def list_devices():
    """Dispositivos WASAPI como {nombre: índice}: micros, cascos, cables, y los de Windows por defecto."""
    api = next(a for a in sd.query_hostapis() if "WASAPI" in a["name"])
    mics, phones, cables = {}, {}, {}
    default_mic = default_phones = None
    for index in api["devices"]:
        dev = sd.query_devices(index)
        name = dev["name"]
        if dev["max_input_channels"] > 0:
            if not is_virtual(name):
                mics[name] = index
                if index == api["default_input_device"]:
                    default_mic = name
        elif is_virtual(name):
            cables[name] = index
        else:
            phones[name] = index
            if index == api["default_output_device"]:
                default_phones = name
    return {"mics": mics, "phones": phones, "cables": cables,
            "default_mic": default_mic or next(iter(mics), None),
            "default_phones": default_phones or min(
                phones, key=lambda n: not any(w in n.lower() for w in EARS), default=None),  # mejor unos cascos que un monitor
            # según el idioma se llama "CABLE Input" o "Altavoces"; la de 16 canales no es la normal
            "default_cable": min(cables, key=lambda n: ("16" in n, "vb-audio" not in n.lower()),
                                 default=None)}


def device_signature():
    """Lista de dispositivos según Windows, el predeterminado primero. PortAudio no se entera de los cambios."""
    class Caps(ctypes.Structure):  # el principio de WAVEINCAPSW y WAVEOUTCAPSW es igual
        _fields_ = [("mid", wintypes.WORD), ("pid", wintypes.WORD), ("version", wintypes.UINT),
                    ("name", wintypes.WCHAR * 32), ("rest", ctypes.c_byte * 32)]
    winmm, found = ctypes.windll.winmm, []
    for count, read, size in ((winmm.waveInGetNumDevs, winmm.waveInGetDevCapsW, 80),
                              (winmm.waveOutGetNumDevs, winmm.waveOutGetDevCapsW, 84)):
        names = []
        for i in range(count()):
            caps = Caps()
            read(ctypes.c_size_t(i), ctypes.byref(caps), size)
            names.append(caps.name)
        found.append(tuple(names))
    return tuple(found)


def has_tone(wave):
    """Si se repite igual entre 100 y 1500 veces por segundo, como la voz. wave: 20 ms a 12 kHz."""
    half = len(wave) // 2
    last = wave[half:]
    past = np.lib.stride_tricks.sliding_window_view(wave[:-8], half)  # lo mismo, de 8 a 120 muestras antes
    match = past @ last
    size = np.sqrt((past ** 2).sum(axis=1) * float(last @ last)) + 1e-9
    return float((match / size).max()) > 0.85


class Denoiser:
    """RNNoise: red neuronal que deja la voz y borra teclado, ventilador, etc."""

    def __init__(self):
        lib = ctypes.CDLL(str(Path(__file__).resolve().parent / "rnnoise.dll"))
        lib.rnnoise_create.restype = ctypes.c_void_p
        lib.rnnoise_create.argtypes = [ctypes.c_void_p]
        lib.rnnoise_process_frame.restype = ctypes.c_float
        lib.rnnoise_process_frame.argtypes = [ctypes.c_void_p] * 3
        if lib.rnnoise_get_frame_size() != BLOCK:
            raise RuntimeError("rnnoise.dll no es compatible")
        self.lib = lib
        self.state = lib.rnnoise_create(None)

    def process(self, block):
        """Devuelve (bloque limpio, probabilidad de que haya voz)."""
        data = (block * 32768).astype(np.float32)
        out = np.empty(BLOCK, dtype=np.float32)
        voice = self.lib.rnnoise_process_frame(self.state, out.ctypes.data, data.ctypes.data)
        return out / 32768, voice


class Player:
    """Sonidos que están sonando en una salida concreta. El mismo puede sonar varias veces a la vez."""

    def __init__(self, volumes, top=None):
        self.volumes = volumes  # volumen propio de cada sonido; 1 si no está
        self.top = top  # volumen máximo en esta salida
        self.gain = 1.0
        self.lock = threading.Lock()
        self.voices = {}  # nombre: lista de [datos, posición], la última lanzada al final
        self.limit = 1.0
        self.tail = np.zeros(0, dtype=np.float32)  # final suave de lo que se acaba de parar

    def play(self, key, data):
        with self.lock:
            copies = self.voices.setdefault(key, [])
            if len(copies) < MAX_COPIES:
                copies.append([data, 0])

    def stop(self):
        with self.lock:
            for key in list(self.voices):
                self._fade(key)

    def stop_one(self, key):
        with self.lock:
            self._fade(key)

    def _louder(self, key, chunk):
        """Aplica el volumen del sonido. Por encima de CLEAN recorta los picos: así suena más fuerte de verdad."""
        volume = self.volumes.get(key, 1.0)
        if self.top:
            volume = min(volume, self.top)
        chunk = chunk * volume
        if volume > CLEAN and self.gain > 0:
            peak = LIMIT / self.gain
            chunk = np.clip(chunk, -peak, peak)
        return chunk

    def _fade(self, key):
        """Quita un sonido dejando que se apague en 40 ms, para que no suene un chasquido."""
        tail = np.zeros(FADE, dtype=np.float32)
        for data, pos in self.voices.pop(key, []):
            chunk = data[pos:pos + FADE]
            tail[:len(chunk)] += self._louder(key, chunk)
        tail *= np.linspace(1, 0, FADE, dtype=np.float32)
        tail[:len(self.tail)] += self.tail
        self.tail = tail

    def progress(self):
        """{nombre: (por dónde va la última copia, cuántas suenan)}"""
        with self.lock:
            return {key: (copies[-1][1] / len(copies[-1][0]), len(copies)) for key, copies in self.voices.items()}

    def mix(self, frames, gain=1.0):
        out = np.zeros(frames, dtype=np.float32)
        with self.lock:
            self.gain = gain
            for key, copies in list(self.voices.items()):
                for voice in copies:
                    data, pos = voice
                    chunk = data[pos:pos + frames]
                    out[:len(chunk)] += self._louder(key, chunk)
                    voice[1] = pos + frames
                copies[:] = [voice for voice in copies if voice[1] < len(voice[0])]
                if not copies:
                    del self.voices[key]
            if len(self.tail):
                rest = self.tail[:frames]
                out[:len(rest)] += rest
                self.tail = self.tail[frames:]
        out *= gain
        # limitador: si se juntan muchos, baja el conjunto en vez de saturar; se recupera en medio segundo
        peak = float(np.abs(out).max()) if frames else 0.0
        start, wanted = self.limit, min(1.0, LIMIT / peak) if peak else 1.0
        self.limit = wanted if wanted < start else min(wanted, start + 0.02)
        if start < 1 or self.limit < 1:
            ramp = np.full(frames, self.limit, dtype=np.float32)
            if start > self.limit:  # baja en 1 ms para no hacer clic
                ramp[:48] = np.linspace(start, self.limit, min(48, frames), dtype=np.float32)
            else:
                ramp = np.linspace(start, self.limit, frames, dtype=np.float32)
            out *= ramp
        return out


class Engine:
    def __init__(self):
        self.mic_on = True
        self.mic_gain = 1.0
        self.friends_gain = 0.3
        self.phones_gain = 0.4
        self.gate = -42.0
        self.gate_open = True
        self.gate_hold = 0
        self.gate_amount = 0.0
        self.gate_delay = deque()
        self.voice_only = True
        self._forget_mic()
        try:
            self.denoiser = Denoiser()
        except Exception:
            self.denoiser = None
        self.mic_level = 0.0
        self.volumes = {}
        self.to_discord = Player(self.volumes)
        self.to_phones = Player(self.volumes, CLEAN)
        self.streams = []
        self.probe = np.zeros(0, dtype=np.float32)  # pitido que no se oye, para comprobar que llega
        self.beats = {}  # última señal de vida de cada dispositivo abierto
        self.discord_ok = False
        self.phones_ok = False
        self.mic_lock = threading.Lock()
        self.mic_buf = np.zeros(0, dtype=np.float32)
        self.mic_primed = False

    def _forget_mic(self):
        self.raw = np.zeros(CLEAN_DELAY, dtype=np.float32)  # el micro sin limpiar, a la par que el limpio
        self.loudness = deque(maxlen=SHOUT_BLOCKS)
        self.recent = np.zeros(BLOCK // 2, dtype=np.float32)  # los últimos 20 ms, a 12 kHz
        self.tones = self.steady = 0  # bloques seguidos con tono y sin golpes
        self.quietest = deque(maxlen=STEADY // 50)  # el bloque más flojo de cada medio segundo
        self.floor, self.floor_blocks = 0.0, 0
        self.shout = 0  # bloques que quedan de dejar pasar el micro tal cual
        self.shout_amount = 0.0
        self.before = deque(maxlen=6)  # energía del micro y de lo que deja RNNoise
        self.after = deque(maxlen=6)

    # --- callbacks (hilo de audio) ---
    def _shouting(self, mono):
        """Si suena algo fuerte y seguido. RNNoise solo conoce voces normales: borra gritos y voces raras."""
        level = 20 * np.log10(float(np.sqrt(np.mean(mono ** 2))) + 1e-9)
        self.loudness.append(level)
        self.floor, self.floor_blocks = min(self.floor, level), self.floor_blocks + 1
        if self.floor_blocks == 50:
            self.quietest.append(self.floor)
            self.floor, self.floor_blocks = 0.0, 0
        steady = min(self.quietest) if len(self.quietest) == self.quietest.maxlen else -99
        enough = max(max(self.gate, -44) + SHOUT_OVER, max(self.loudness) - 12, steady + 10)
        self.recent = np.concatenate((self.recent[BLOCK // 4:], mono.reshape(-1, 4).mean(axis=1)))
        if level < enough:
            self.tones = self.steady = 0
            return False
        self.tones = self.tones + 1 if has_tone(self.recent) else 0
        if self.tones >= SHOUT_TONE:
            return True
        power = 10 ** (np.array(self.loudness) / 10)  # teclear muy rápido va a golpes: casi todo está en unos pocos bloques
        full = sum(old >= enough for old in self.loudness) >= SHOUT_FULL and np.median(power) > 0.5 * power.mean()
        self.steady = self.steady + 1 if full else 0
        return self.steady >= 3

    def _clean(self, mono):
        """Devuelve (bloque sin ruido, probabilidad de voz). Los gritos pasan tal cual."""
        loud = self._shouting(mono)
        clean, voice = self.denoiser.process(mono)
        self.raw = np.concatenate((self.raw, mono))
        raw, self.raw = self.raw[:BLOCK], self.raw[BLOCK:]
        self.before.append(float(np.mean(raw ** 2)))
        self.after.append(float(np.mean(clean ** 2)))
        if loud and (voice < VOICE_MIN or sum(self.after) < SHOUT_LOST ** 2 * sum(self.before)):
            self.shout = SHOUT_HOLD
        elif self.shout:
            self.shout -= 1
        shouting = self.shout > 0
        start = self.shout_amount
        self.shout_amount = min(1.0, start + 0.5) if shouting else max(0.0, start - 0.1)
        if start or self.shout_amount:
            blend = np.linspace(start, self.shout_amount, BLOCK, dtype=np.float32)
            clean = clean * (1 - blend) + raw * blend
        return clean, 1.0 if shouting else voice

    def _apply_gate(self, mono):
        """Silencia el micro si no hablas y, con voice_only, borra lo que no sea voz."""
        voice = 1.0
        if self.voice_only and self.denoiser and len(mono) == BLOCK:
            mono, voice = self._clean(mono)
        level = 20 * np.log10(float(np.sqrt(np.mean(mono ** 2))) + 1e-9)
        if voice >= VOICE_MIN and (self.gate <= GATE_OFF or level >= self.gate):
            self.gate_hold = GATE_HOLD
        elif self.gate_hold > 0:
            self.gate_hold -= 1
        self.gate_open = self.gate_hold > 0
        start = self.gate_amount
        # abre en 10 ms y cierra en unos 100 ms, para que no haga clics
        self.gate_amount = 1.0 if self.gate_open else max(0.0, start - 0.1)
        self.gate_delay.append(mono)
        if len(self.gate_delay) <= GATE_DELAY:
            return np.zeros(0, dtype=np.float32)
        block = self.gate_delay.popleft()
        return block * np.linspace(start, self.gate_amount, len(block), dtype=np.float32)

    def _mic_cb(self, indata, frames, time, status):
        self.beats["micro"] = monotonic()
        mono = indata.mean(axis=1)
        self.mic_level = max(float(np.abs(mono).max()), self.mic_level * 0.9)
        gated = self._apply_gate(mono)
        with self.mic_lock:
            self.mic_buf = np.concatenate((self.mic_buf, gated))
            if len(self.mic_buf) > MIC_MAX:
                self.mic_buf = self.mic_buf[-MIC_TARGET:]

    def _take_mic(self, frames):
        with self.mic_lock:
            if not self.mic_primed and len(self.mic_buf) >= max(MIC_TARGET, frames):
                self.mic_primed = True
            if self.mic_primed and len(self.mic_buf) >= frames:
                out, self.mic_buf = self.mic_buf[:frames], self.mic_buf[frames:]
                return out
            self.mic_primed = False
        return np.zeros(frames, dtype=np.float32)

    def _discord_cb(self, outdata, frames, time, status):
        self.beats["cable virtual"] = monotonic()
        mic = self._take_mic(frames)
        mix = self.to_discord.mix(frames, self.friends_gain)
        if self.mic_on:
            mix = mix + mic * self.mic_gain
        if len(self.probe):
            piece, self.probe = self.probe[:frames], self.probe[frames:]
            mix[:len(piece)] += piece
        outdata[:] = np.clip(mix, -1, 1)[:, None]

    def _phones_cb(self, outdata, frames, time, status):
        self.beats["cascos"] = monotonic()
        outdata[:] = np.clip(self.to_phones.mix(frames, self.phones_gain), -1, 1)[:, None]

    # --- control ---
    def close(self):
        for stream in self.streams:
            try:
                stream.close()
            except Exception:
                pass
        self.streams = []
        self.beats = {}
        self.discord_ok = self.phones_ok = False
        self.mic_level = 0.0
        self.mic_buf = np.zeros(0, dtype=np.float32)
        self.mic_primed = False
        self.gate_delay.clear()
        self._forget_mic()
        self.stop_all()
        for player in (self.to_discord, self.to_phones):
            player.tail = np.zeros(0, dtype=np.float32)

    def _open(self, kind, index, callback):
        if kind is sd.OutputStream:
            try:
                stream = PrivateOutput(index, SR, BLOCK, callback)
                stream.start()
                self.streams.append(stream)
                return
            except Exception:
                pass  # Windows antiguo: salida normal, que sí se oye al compartir pantalla
        channels_key = "max_input_channels" if kind is sd.InputStream else "max_output_channels"
        stream = kind(
            device=index, samplerate=SR, blocksize=BLOCK, dtype="float32", latency=0.03,
            channels=min(2, sd.query_devices(index)[channels_key]), callback=callback,
            extra_settings=sd.WasapiSettings(auto_convert=True))
        self.streams.append(stream)
        stream.start()

    def start(self, mic, cable, phones):
        """Abre los dispositivos (índices o None). Devuelve la lista de errores."""
        self.close()
        errors = []
        for label, index, kind, callback in (
                ("micro", mic, sd.InputStream, self._mic_cb),
                ("cable virtual", cable, sd.OutputStream, self._discord_cb),
                ("cascos", phones, sd.OutputStream, self._phones_cb)):
            if index is None:
                continue
            try:
                self._open(kind, index, callback)
                self.beats[label] = monotonic()
                if label == "cable virtual":
                    self.discord_ok = True
                elif label == "cascos":
                    self.phones_ok = True
            except Exception as exc:
                errors.append(f"No se pudo abrir {label}: {exc}")
        return errors

    def playing(self):
        """Nombres de los sonidos que están sonando ahora."""
        return set(self.progress())

    def progress(self):
        """Lo que está sonando: {nombre: (por dónde va, de 0 a 1, y cuántas veces a la vez)}."""
        return {**self.to_phones.progress(), **self.to_discord.progress()}

    def lost(self):
        """Dispositivos abiertos que han dejado de responder, por ejemplo al desenchufarlos."""
        now = monotonic()
        return [label for label, beat in list(self.beats.items()) if now - beat > 3]

    def play(self, key, data, only_me=False):
        if self.discord_ok and not only_me:
            self.to_discord.play(key, data)
        if self.phones_ok:
            self.to_phones.play(key, data)

    def stop_one(self, key):
        self.to_discord.stop_one(key)
        self.to_phones.stop_one(key)

    def stop_all(self):
        self.to_discord.stop()
        self.to_phones.stop()
