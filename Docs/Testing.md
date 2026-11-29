# Testing in VRChat

The headless tests run everything in ClientSim, which has one player and doesn't sync. These checks need the VRChat client. Use a world with the `Tacview` and `Tacview Table` prefabs and a few vehicles.

**Setup:** two clients, A and B, on different accounts, with A as the instance owner. Build & Test can start two clients on one PC. A third client, C, is for the late-joiner checks. Write down how long each step marked "time it" takes.

## Sharing

1. A records about a minute of flying, then clicks **Preview**. A sees the recording; B's table doesn't change.
2. A trims it, then clicks **Play for Everyone**. A's progress says it's sending, and B's says it's receiving. Time it. Both tables then show the recording paused at the start.
3. Play, pause, change speed, drag the timeline and jump between kills, on A, then on B. Both tables stay together within about a quarter of a second.
4. C joins while it plays. C's table loads it and plays at the same time as the others. Time it.
5. A leaves. The recording stays on B's and C's tables, and the controls still work.

## Lock

6. A clicks **Lock / Unlock**. B's playback buttons grey out and do nothing. B can still preview and export their own recordings, but can't play one for everyone.
7. B tries to play a recording for everyone anyway, through the API if it's handy. Nothing changes on anyone's table.
8. A unlocks. B's buttons work again.

## Saved recordings

9. A clicks **Save To Slot** on slot 1. On B, **Player >** shows A's recordings, with slot 1 naming A as the recorder. Time how long it takes to appear for B.
10. B clicks **Load Slot** on A's slot 1, then **Copy to Mine**. B's slot 1 now holds it, and it plays the same.
11. A leaves and rejoins. A's slot 1 is still there. B saw A's slots go when A left.
12. A saves until the budget is full. The next save says it's too big, with the space left, and nothing is overwritten.
13. A loads a saved recording, trims it, and saves it to the same slot. It's smaller, and it plays the same over the part that was kept.
14. If the world has player object slots: repeat 9 to 11 with one, and check B sees it.

## Loading from a URL

15. Convert a log, and host one of the `.jstc` files on GitHub (a raw file link), and another somewhere not on VRChat's allow list.
16. With untrusted URLs off, load the GitHub one: it opens in the preview and plays like the original. The other one says it couldn't download, until untrusted URLs are turned on.
17. A plays the loaded one for everyone. B's table shows it, although B never downloaded it.

## Export and Tacview

18. Export the preview, a trimmed preview, the shared recording and a saved one. Convert the log. Each opens in Tacview, the shared and saved ones name their recorder as the author, and the trimmed ones start at the trim.

## SaccFlight

19. A real dogfight: guns, a missile and a bomb that hit, a kill, a respawn, a take-off and a landing. In Tacview and on the table: tracers, the missile's path and the bomb's fall, the explosions, the kill on the timeline, and the respawned plane coming back.
20. Send that log, so the frame-thinning tolerances can be checked against real noise.
