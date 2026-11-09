"""Воспроизводимый синтез исходных UI-клипов; только стандартная библиотека Python."""
from pathlib import Path
import math
import random
import struct
import wave

OUTPUT = Path(__file__).resolve().parents[2] / "Assets/Resurses/Audio/UI"
RATE = 44100


def render(name, duration, sound):
    samples = [sound(i / RATE) for i in range(round(duration * RATE))]
    peak = max(abs(value) for value in samples) or 1
    # Запас до перегрузки, плавные границы без щелчков обрезки.
    pcm = bytearray()
    for i, value in enumerate(samples):
        fade = min(1, i / (RATE * .002), (len(samples) - 1 - i) / (RATE * .008))
        pcm.extend(struct.pack("<h", round(value / peak * .68 * fade * 32767)))
    with wave.open(str(OUTPUT / (name + ".wav")), "wb") as file:
        file.setnchannels(1)
        file.setsampwidth(2)
        file.setframerate(RATE)
        file.writeframes(pcm)


def wood(t, pitch=1):
    return sum(gain * math.sin(math.tau * frequency * pitch * t) * math.exp(-decay * t)
               for frequency, gain, decay in [(420, 1, 65), (1130, .45, 85), (2470, .18, 110)])


def paper(direction):
    rng = random.Random(1000 + direction)
    previous = 0

    def sample(t):
        nonlocal previous
        white = rng.uniform(-1, 1)
        previous = .82 * previous + .18 * white
        envelope = math.sin(math.pi * min(1, t / .19)) ** 1.5
        rustle = (white - previous) * .20 + previous
        return rustle * envelope + .16 * math.sin(math.tau * (280 * t + direction * 180 * t * t)) * envelope

    return sample


def coins(t):
    result = 0
    for start, frequency in [(0, 1760), (.065, 2349), (.12, 2794)]:
        age = t - start
        if age >= 0:
            attack = min(1, age / .003)
            result += attack * math.exp(-age * 23) * (
                math.sin(math.tau * frequency * age) + .25 * math.sin(math.tau * frequency * 2.71 * age))
    return result


if __name__ == "__main__":
    OUTPUT.mkdir(parents=True, exist_ok=True)
    render("Click", .12, wood)
    render("Hover", .075, lambda t: wood(t, 1.35))
    render("Open", .19, paper(1))
    render("Close", .19, paper(-1))
    render("Success", .36, coins)
    render("Reject", .22, lambda t: math.sin(math.tau * (220 * t - 100 * t * t)) * math.exp(-18 * t)
           + .3 * math.sin(math.tau * 330 * t) * math.exp(-25 * t))
