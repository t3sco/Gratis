using System;

namespace Gratis.Controllers;

internal sealed class AethernetPadInputState {
    private const long RepeatDelayMs = 300, RepeatIntervalMs = 90;
    private readonly long[] repeatAt = new long[16];
    private ushort previous;
    private bool armed;

    public void Reset() {
        previous = 0;
        armed = false;
        Array.Clear(repeatAt);
    }

    public (ushort Pressed, ushort Repeated) Read(ushort held, ushort repeatable, long now) {
        if (!armed) {
            armed = held == 0;
            return default;
        }

        var pressed = (ushort)(held & ~previous);
        var repeating = held & repeatable;
        ushort repeated = 0;
        for (var i = 0; repeating != 0; i++, repeating >>= 1) {
            if ((repeating & 1) == 0)
                continue;
            var bit = (ushort)(1 << i);
            if ((pressed & bit) != 0) {
                repeatAt[i] = now + RepeatDelayMs;
            }
            else if (now >= repeatAt[i]) {
                repeated |= bit;
                repeatAt[i] = now + RepeatIntervalMs;
            }
        }
        previous = held;
        return (pressed, repeated);
    }
}
