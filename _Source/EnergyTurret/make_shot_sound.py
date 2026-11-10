# Synthesises the energy turret shot: a short punchy "pew" for rapid fire (about 5 shots per second).
# Layers: attack snap, FM zap sweeping down, sub thump, electric crackle, short room tail.
# Writes several variations (16-bit mono WAV) plus a spectrogram PNG for checking.
#
# Run with any Python 3 that has numpy (Blender's bundled python works):
#   python make_shot_sound.py <out_dir> [count]

import math, os, struct, sys, wave, zlib
import numpy as np

SR = 44100


def env_exp(t, attack, tau):
    a = np.clip(t / attack, 0.0, 1.0)
    return a * np.exp(-np.maximum(t - attack, 0.0) / tau)


def one_pole_lp(x, cutoff):
    k = 1.0 - math.exp(-2.0 * math.pi * cutoff / SR)
    y = np.empty_like(x)
    acc = 0.0
    for i, v in enumerate(x):
        acc += k * (v - acc)
        y[i] = acc
    return y


def one_pole_hp(x, cutoff):
    return x - one_pole_lp(x, cutoff)


def bandpass(x, centre, q):
    # RBJ biquad band-pass (constant 0 dB peak gain)
    w = 2.0 * math.pi * centre / SR
    alpha = math.sin(w) / (2.0 * q)
    b0, b1, b2 = alpha, 0.0, -alpha
    a0, a1, a2 = 1.0 + alpha, -2.0 * math.cos(w), 1.0 - alpha
    b0, b1, b2, a1, a2 = b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0
    y = np.zeros_like(x)
    x1 = x2 = y1 = y2 = 0.0
    for i, v in enumerate(x):
        o = b0 * v + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1, y2, y1 = x1, v, y1, o
        y[i] = o
    return y


def shot(seed, length=0.34):
    rng = np.random.default_rng(seed)
    n = int(SR * length)
    t = np.arange(n) / SR
    jitter = lambda a, b: a + (b - a) * rng.random()

    # 1) FM zap: carrier sweeps down exponentially, modulator index decays -> bright start, round end
    f0, f1 = jitter(2300, 2700), jitter(380, 470)
    sweep_tau = jitter(0.045, 0.055)
    freq = f1 + (f0 - f1) * np.exp(-t / sweep_tau)
    phase = 2 * math.pi * np.cumsum(freq) / SR
    ratio = jitter(1.48, 1.56)
    index = 3.2 * np.exp(-t / 0.035) + 0.4
    zap = np.sin(phase + index * np.sin(phase * ratio))
    zap = np.tanh(1.8 * zap) / np.tanh(1.8)                 # slight saturation = buzz
    zap += 0.35 * np.sin(phase * 0.5)                         # sub-octave body
    zap *= env_exp(t, 0.0015, jitter(0.055, 0.065))

    # 2) attack snap: very short bright noise burst + click
    noise = rng.standard_normal(n)
    snap = one_pole_hp(noise, 2500) * env_exp(t, 0.0004, 0.006)
    click = np.sin(2 * math.pi * 5200 * t) * env_exp(t, 0.0002, 0.0025)

    # 3) sub thump: 110 -> 48 Hz
    tf = 48 + 62 * np.exp(-t / 0.03)
    thump = np.sin(2 * math.pi * np.cumsum(tf) / SR) * env_exp(t, 0.002, 0.05)

    # 4) electric crackle: band-passed noise chopped by random gates
    crack = bandpass(noise, jitter(3800, 4600), 2.2)
    gate = np.repeat(rng.random(n // 180 + 1) > 0.45, 180)[:n].astype(float)
    gate = one_pole_lp(gate, 900)
    crack *= gate * env_exp(t, 0.001, 0.035)

    dry = 0.62 * zap + 0.55 * snap + 0.18 * click + 0.75 * thump + 0.9 * crack

    # 5) short room tail: convolve with decaying, low-passed noise (~150 ms)
    ir_n = int(SR * 0.16)
    ir_t = np.arange(ir_n) / SR
    ir = one_pole_lp(rng.standard_normal(ir_n), 3500) * np.exp(-ir_t / 0.045)
    ir /= np.sqrt(np.sum(ir ** 2))
    wet = np.convolve(dry, ir)[:n]
    out = dry + 0.16 * wet

    out = one_pole_hp(out, 35)                                # remove DC / rumble
    fade = np.clip((length - t) / 0.05, 0.0, 1.0)
    out *= fade
    out /= np.max(np.abs(out)) + 1e-9
    return out * 10 ** (-1.0 / 20)                            # peak -1 dBFS


def write_wav(path, x):
    pcm = (np.clip(x, -1, 1) * 32767).astype('<i2')
    with wave.open(path, 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def write_png(path, rgb):
    h, w, _ = rgb.shape
    raw = b''.join(b'\x00' + rgb[y].tobytes() for y in range(h))

    def chunk(tag, data):
        return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff)
    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0))
    png += chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b'')
    with open(path, 'wb') as f:
        f.write(png)


def spectrogram(signals, path):
    # waveform strip on top of a log-magnitude spectrogram (0..11 kHz), one column per variation
    cols = []
    for x in signals:
        win, hop = 512, 64
        frames = [x[i:i + win] * np.hanning(win) for i in range(0, len(x) - win, hop)]
        mag = np.abs(np.fft.rfft(np.array(frames), axis=1))[:, :256]
        db = 20 * np.log10(mag + 1e-6)
        db = np.clip((db - db.max() + 70) / 70, 0, 1).T[::-1]
        spec = np.repeat(np.repeat(db, 2, axis=0), 2, axis=1)
        h, w = spec.shape
        img = np.zeros((h + 120, w, 3), np.uint8)
        img[120:, :, 0] = (spec ** 1.5 * 255).astype(np.uint8)
        img[120:, :, 1] = (spec ** 0.9 * 200).astype(np.uint8)
        img[120:, :, 2] = (np.sqrt(spec) * 255).astype(np.uint8)
        env = np.array([np.max(np.abs(x[int(i * len(x) / w):int((i + 1) * len(x) / w) + 1])) for i in range(w)])
        for i, e in enumerate(env):
            half = int(e * 55)
            img[60 - half:60 + half + 1, i] = (230, 230, 230)
        cols.append(img)
        cols.append(np.full((h + 120, 6, 3), 40, np.uint8))
    write_png(path, np.concatenate(cols[:-1], axis=1))


def main():
    out_dir = sys.argv[1]
    count = int(sys.argv[2]) if len(sys.argv) > 2 else 4
    os.makedirs(out_dir, exist_ok=True)
    sigs = []
    for i in range(count):
        x = shot(seed=1000 + i * 17)
        sigs.append(x)
        path = os.path.join(out_dir, f"SFX_EnergyShot_{i + 1:02d}.wav")
        write_wav(path, x)
        print("wrote", path, f"{len(x) / SR:.2f}s")
    spectrogram(sigs, os.path.join(os.path.dirname(os.path.abspath(__file__)), "shot_spectrogram.png"))


if __name__ == "__main__":
    main()
