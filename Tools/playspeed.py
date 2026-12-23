#!/usr/bin/env python3
"""How fast was normal play? Read from the player's saves, no timers and no test needed.

The game keeps the last ~200 letters and messages in every save, and each message with the real time, the frame and the
game tick it appeared at. Two messages in a row give ticks and frames per second for the stretch between them.

  python3 -I Tools/playspeed.py SAVE.rws [more saves ...]     give all autosaves of the session: each one only reaches back ~100 messages

A stretch holds pauses and slower speeds too, so only the fastest ones say how fast the game runs at top speed. Compare
those between runs of the same colony, and only roughly: what goes on in the colony differs. Message texts are not printed.
"""
import re
import sys
import xml.etree.ElementTree as ET

SHORTEST = 10.0  # seconds; messages that come closer together are joined


def messages(path):
    block = re.search(rb"<archivables>(.*?)</archivables>", open(path, "rb").read(), re.S)
    for li in ET.fromstring(block.group(0)) if block else ():
        t, frame, tick = (li.findtext(k) for k in ("startingTime", "startingFrame", "startingTick"))
        if t and frame and tick and float(t) > 0:  # letters have no time; -99999 = taken off the screen by hand
            yield int(tick), float(t), int(frame)


def runs(points):
    """The clock starts again with every start of the game: a run ends where it falls."""
    out = []
    for p in sorted(points):
        if not out or p[1] < out[-1][-1][1] - 0.01:
            out.append([])
        out[-1].append(p)
    return out


def main(paths):
    for run in runs({p for path in paths for p in messages(path)}):
        parts, a = [], run[0]
        for b in run[1:]:
            seconds = b[1] - a[1]
            if seconds >= SHORTEST:
                parts.append(((b[0] - a[0]) / seconds, seconds, (b[2] - a[2]) / seconds, a[0]))
                a = b
        if len(parts) < 10:
            continue
        parts.sort(reverse=True)
        ticks, total = sum(p[0] * p[1] for p in parts), sum(p[1] for p in parts)

        def share(q):  # the fastest stretches that hold this share of all ticks ran at least this fast
            seen = 0.0
            for p in parts:
                seen += p[0] * p[1]
                if seen >= ticks * q:
                    return p[0]

        long = [p for p in parts if p[1] >= 60]
        print(f"\nTicks {run[0][0]}-{run[-1][0]}: {total / 60:.0f} minutes in {len(parts)} stretches, {ticks / total:.0f} ticks per second with pauses and slow speeds")
        print(f"  the fastest tenth of all ticks at {share(.1):.0f} TPS or more, the fastest quarter at {share(.25):.0f}; best stretch of a minute or more: {long[0][0]:.0f}" if long else "")
        for tps, seconds, fps, tick in parts[:10]:
            print(f"  {tps:4.0f} TPS over {seconds:4.0f} s at {fps:4.1f} FPS, from tick {tick}")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    main(sys.argv[1:])
