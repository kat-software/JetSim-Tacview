# Why the compact format is the way it is

What was measured while the compact format took shape, before its first release. Playback.md has the layout. "Before" in the tables is an earlier attempt that was never released: blocks of 16 values at one bit width, with quaternions.

## What makes it small

| Recording | Before | Range coder | Huffman lengths |
|---|---|---|---|
| Sample log: 2 parked jets, 56 bullets, 28 s (real) | 1,121 B | 525 B | 1,010 B |
| Dogfight: 4 jets, 10 min | 26,919 B | 15,391 B (−43%) | 17,015 B (−37%) |
| Same, parked the first 5 min | 14,241 B | 8,368 B (−41%) | 9,353 B (−34%) |
| Gunfight: 4 jets, 10 min, guns | 61,218 B | 29,900 B (−51%) | 32,672 B (−47%) |
| Lobby: 16 jets, 10 min, guns | 244,644 B | 124,947 B (−49%) | 135,884 B (−44%) |

Those changes, biggest first:

1. **Rotation as yaw, pitch and roll in 1/512 turns** (0.7° steps) instead of a quaternion's 4 components: 3 channels instead of 4, and each moves less. About −18% on its own.
2. **Entropy coding** with an adaptive binary range coder (LZMA's) instead of blocks at one bit width: −14%, more with the better predictions below.
3. **Prediction by time, not by index:** kept frames are unevenly spaced, so a straight line through the last two uses their times.
4. **Position from the nose and the speed:** the last position, moved along the average of the two frames' noses at their speeds for the time between them. The decoder reads rotation and speed first.
5. **Bullets:** within one check, bullets from a gun lie on a line, so each one's position comes from the two before it along that line. A bullet's death time is counted from its spawn, since most live exactly their full lifetime. Velocity is in 4 m/s steps and position in 2 m (they're spread by several m/s anyway), hits in 4 m and 1/20 s, against their 10 m radius.
6. **Speed in 2 m/s.**

Two more rounds were measured on real flying: 35 three-minute stretches of DCS dogfights from Tacview files, resampled to the recorder's 4 frames a second, plus two recordings made in VRChat, 110 flights in all:

| | Bytes |
|---|---|
| The changes above, with a checksum, health and fuel | 140,205 |
| + the drift in the position guess | 120,146 (−14.3%) |
| + taking out kept frames that aren't needed | 111,236 (−20.7%) |
| + texts by number, trained statistics, event times in 0.01 s | 107,548 (−23.3%) |
| + rotations and positions on frames of their own | 99,048 (−29.4%) |

The worst error over everything is 2.57 m and 2.48° against the recorded flight, quantizing included.

- **The drift:** the nose and speed say where the next kept position should be, but a jet flies where its nose isn't, by its angle of attack and the wind. So the guess also carries on how fast the last one was off. Synthetic flights without much angle of attack don't gain from it.
- **Taking out kept frames:** the greedy pass guesses its tangents, so some frames it keeps aren't needed once the rest are known. Afterwards, one pass takes each out if the tolerance holds without it, or swaps two for the one halfway between. It looks at 2 to 3 frames per recorded frame. Encoding isn't slower in Udon, since there's less left to code. Trying every place between the two, and more passes, gets 1% more for twice the work.
- **Texts by number:** each text is written once, header and all. A symbol table, in short.
- **Trained statistics:** the range coder's tables for the tracks start from what they usually are, instead of flat. It's what a trained zstd dictionary does, and it matters for short recordings: 5 to 7% on the smallest real one, under 1% on the rest.
- **Rotations and positions apart:** a frame used to be kept when either couldn't be rebuilt without it, with both. Guided weapons, stood in for by 424 stretches of 15 s of those flights, went from 112.9 to 107.5 bytes each. The shorter VRChat recording, 601 bytes, got 6 bytes bigger, since a track now has two counts.

Loosening the tolerances is a separate lever: at the first table's stage, 3 m and 3° took the dogfight from 15.4 to 12.7 KB, and 5 m and 4° to 10.9 KB. On the table at 1:12,500, 5 m is 0.4 mm; in Tacview it's visible up close.

## Real network noise

Measured on a real dogfight: two players in SF-1s, 10 minutes, 2,407 frames at 4 a second, recorded on one of their PCs. The noise is how far each frame is from a cubic through the two before and the two after, scaled for what the cubic's own points add. It includes the jet's real jerk, so the noise itself is less.

| | Recorder's own jet | The other player's |
|---|---|---|
| Position, median | 0.17 m | 0.14 m |
| Position, 99% | 0.89 m | 0.98 m |
| Worst error after thinning | 2.33 m, 2.35° | 2.41 m, 2.29° |

The other player's jet is no noisier than the recorder's own, and both are well inside the 2 m tolerance, so no frames are kept for the sake of noise. Rotations can't be told apart like that: the jets turn at 60° a second in the median and 200° at the 95th percentile, so a frame is 2° off a line between its neighbours in the median, and 55% of rotations are kept. That's flying, not noise.

| Tolerance | Every bullet | Bursts |
|---|---|---|
| 1 m, 1° | 21,769 B | 15,598 B |
| 2 m, 2° | 20,250 B | 14,079 B |
| 3 m, 3° | 19,126 B | 12,954 B |
| 5 m, 4° | 17,990 B | 11,819 B |

So it stays at 2 m and 2°. Half again as much error would save 8% of a share. This was one fight on one connection. A worse connection hasn't been measured.

## The decoder's cost in Udon

Measured headless in Udon (Unity 6), decoding a gunfight's 61,471 values, five runs each, every decoder checked against the values' checksum.

| Decoder | Bytes | Udon time |
|---|---|---|
| Blocks of 16 | 48,357 | 122 to 126 ms |
| Huffman bit lengths, rest plain | 32,051 | 135 to 146 ms |
| Range coder, first try | 29,675 | 584 to 635 ms |
| Range coder, inlined | 29,675 | 414 to 423 ms |
| **Range coder, bit length as one symbol** | 29,621 | 354 to 361 ms |
| Range coder, bit length as one symbol, the rest plain | 30,913 | 279 to 293 ms |

What made the range coder faster:

- **Inlining** (−30%): the bit decoding, byte input and renormalizing written into the one loop instead of three method calls per decision, probabilities kept as `uint` so nothing is cast, and the input padded with zero bytes so it needs no bounds check.
- **Plain bits in groups** of up to 16, coded with one division each, so the decoder reads a group at once instead of a bit at a time. The encoder has to group them the same way, so this is part of the format. It costs nothing in size.
- **The bit length as one symbol** (−15% more, the same size): each value's bit length comes from an adaptive frequency table per channel, with one division and a short search, instead of a unary run of about five binary decisions. The table adds 24 to a symbol each time it's seen, and halves when its total passes 65,536.
- **The top bits under the leading one** stay adaptive. Three cost about 80 ms of the 358. Two keep nearly all the size (within 0.1 to 0.8%); one costs 1.5 to 3%, and none 4 to 6% for 280 ms.

**Huffman bit lengths** were the other choice: about 8% more bytes, decoded about twice as fast. They were an option until just before the first release, but nothing used them.

In all, the harness's 10-minute dogfight of 4 jets encodes in 573 and 788 ms in two runs and decodes in 212 and 266 ms, sliced at 2 ms a frame.

### Zipped

Zipping a whole file saves under 1% with the range coder and 3 to 5% with Huffman (Deflate and Brotli). Zipped Huffman is still bigger than the range coder's output, and zipping would need a Deflate decoder in Udon as well, so it isn't worth it.

## What didn't help

- **ZIP, or anything else, in a shader:** decoding any entropy coder is one long sequential chain, so a GPU only helps if the data is split into many independent streams, and then each stream codes worse.
- **Yaw and pitch from the path,** on the idea that the nose points where the jet goes: worse, by 7% on the dogfight, because the angle of attack in turns is larger than what's left after predicting by time.
- **Rotation from the turn rate** (a quaternion carried on at the last turn's rate): only 1%. Euler angles by time do better.
- **Contexts from the last residual's size** in the range coder: slightly worse, because the models split and learn more slowly. Contexts by how long the gap was: under 0.2%.
- **Dropping speed:** worse, since position prediction needs it.
- **Position in 2 m:** worse, because the same tolerance then keeps more frames.
- **A longer gap than 32 frames between kept frames:** no change; the tolerance stops it first.
- **Adapting faster** (0.6% more), the drift turned with the aircraft (2% more, for matrix work on every kept frame), following the nose through the kept rotations between two positions (no smaller), and training the statistics again on the last layout (0.4%).

How known techniques compare:

| Technique | Here |
|---|---|
| Fixed-point quantization | Yes. Tacview itself truncates times to 0.01 s, which is what frames and events have |
| Columns per object and field, delta of delta, zigzag | Each field's residuals together, delta of delta by time. Entropy coded instead of as varints, which would be 95% bigger |
| Zstd, Brotli or Deflate over the result | 1% smaller at most. Varints of the same residuals and then Deflate are 9% bigger than our coder, and with Brotli at its best the same size |
| Gorilla, Chimp, Elf, ALP | For floats. Ours are whole numbers before they're coded, so there's nothing for them to do |
| Douglas-Peucker, BQS, dead reckoning | Error-bounded thinning with straight lines. Ours does that with the curve the player draws, so it needs fewer points for the same error |
| PILOT-C | Uses the physics of motion. The nose, speed and drift guess is that, for what we keep |
| A trained dictionary | The trained statistics |
| Interned strings | Texts by number |

## How it was measured

The first table's corpus is mostly synthetic. The only real recording is the sample log, which is short and parked. The dogfights fly a random walk of pitch, yaw and roll rates with 0.3 m of noise, and their velocity lags the nose by 0.6 s, so turns have an angle of attack. The guns fire bursts of 0.5 to 2 s every 15 to 45 s at 100 rounds a second, a quarter recorded, checked every 0.2 s like `TV_ParticleBulletSource`, with 4 m/s of spread. 15% of recorded bullets hit something. A real dogfight log from SaccFlight would say more about how many hits there are.

The C# and Udon readers read each other's files to the same positions, 0 mm apart, with guns, weapons and telemetry.
