#!/usr/bin/env python3
"""How fast was normal play? Read from the player's saves, no timers and no test needed.

The game keeps the last ~200 letters and messages in every save, and each message with the real time, the frame and the
game tick it appeared at. Two messages in a row give ticks and frames per second for the stretch between them.

  python3 -I Tools/playspeed.py SAVE.rws [more saves ...]     give all autosaves of the session: each one only reaches back ~100 messages

A stretch holds pauses and slower speeds too, so only the fastest ones say how fast the game runs at top speed. Compare
those between runs of the same colony, and only roughly: what goes on in the colony differs. Message texts are not printed.

The clock and the frames start again with every start of the game. Where neither falls, a restart can't be seen, and whatever was
played around it counts into one stretch (audit of v1.0.62). A "?" marks the stretches to check against the times in Player.log.
"""
import re
import statistics
import sys
import xml.etree.ElementTree as ET

SHORTEST = 10.0  # seconds; messages that come closer together are joined
FEWEST = 5       # stretches; shorter runs say nothing


def messages(path):
    block = re.search(rb"<archivables>(.*?)</archivables>", open(path, "rb").read(), re.S)
    for li in ET.fromstring(block.group(0)) if block else ():
        t, frame, tick = (li.findtext(k) for k in ("startingTime", "startingFrame", "startingTick"))
        if t and frame and tick and float(t) > 0:  # letters have no time; -99999 = taken off the screen by hand
            yield int(tick), float(t), int(frame)


def runs(paths):
    """Messages that follow each other in one of the saves and, by clock and frames, in one run of the game. An older save that was
    loaded again goes its own way from there: what was played twice isn't sorted into each other."""
    after = {}
    for path in paths:
        points = sorted(messages(path))
        for a, b in zip(points, points[1:]):
            if b != a and b[1] >= a[1] and b[2] >= a[2]:
                after.setdefault(a, set()).add(b)
    begun = [[p] for p in sorted(set(after) - {b for bs in after.values() for b in bs})]
    while begun:
        run = begun.pop(0)
        while run[-1] in after:
            nearest, *others = sorted(after[run[-1]])
            begun += [[run[-1], o] for o in others]
            run.append(nearest)
        yield run


def stretches(run):
    a = run[0]
    for b in run[1:]:
        seconds = b[1] - a[1]
        if seconds >= SHORTEST:
            yield (b[0] - a[0]) / seconds, seconds, (b[2] - a[2]) / seconds, a[0]
            a = b


def main(paths):
    left_out = 0
    for run in runs(paths):
        parts = sorted(stretches(run), reverse=True)
        if len(parts) < FEWEST:
            left_out += 1
            continue
        ticks, total = sum(p[0] * p[1] for p in parts), sum(p[1] for p in parts)
        usual = statistics.median(p[2] for p in parts)

        def share(q):  # the fastest stretches that hold this share of all ticks ran at least this fast
            seen = 0.0
            for p in parts:
                seen += p[0] * p[1]
                if seen >= ticks * q:
                    return p[0]

        def doubt(i):
            tps, seconds, fps, _ = parts[i]
            why = ("far faster than any other" if i == 0 and tps > 1.5 * parts[1][0] else
                   "unusual FPS" if abs(fps - usual) > usual / 5 else "long" if seconds > 300 else "")
            return f"   ? {why}: was the game restarted in it?" if why else ""

        long = [p for p in parts if p[1] >= 60]
        print(f"\nTicks {run[0][0]}-{run[-1][0]}: {total / 60:.0f} minutes in {len(parts)} stretches, {ticks / total:.0f} ticks per second with pauses and slow speeds")
        print(f"  the fastest tenth of all ticks at {share(.1):.0f} TPS or more, the fastest quarter at {share(.25):.0f}" + (f"; best stretch of a minute or more: {long[0][0]:.0f}" if long else ""))
        for i, (tps, seconds, fps, tick) in enumerate(parts[:10]):
            print(f"  {tps:4.0f} TPS over {seconds:4.0f} s at {fps:4.1f} FPS, from tick {tick}{doubt(i)}")
    if left_out:
        print(f"\n{left_out} runs with fewer than {FEWEST} stretches left out")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    main(sys.argv[1:])
