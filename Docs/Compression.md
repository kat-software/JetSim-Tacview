# Making the compact format smaller

The investigation behind version 3 of the compact format, which is now built; "Built" at the end says what changed from the plan. The numbers come from a lab that takes the compact format apart into the integer streams it writes, then tries other predictors, representations and coders on the same streams.

## The short version

At today's tolerances (2 m and 2°), these changes together make recordings 41 to 51% smaller:

| Recording | Today | All changes, range coder | All changes, Huffman lengths |
|---|---|---|---|
| Sample log: 2 parked jets, 56 bullets, 28 s (real) | 1,121 B | 525 B | 1,010 B |
| Dogfight: 4 jets, 10 min | 26,919 B | 15,391 B (−43%) | 17,015 B (−37%) |
| Same, parked the first 5 min | 14,241 B | 8,368 B (−41%) | 9,353 B (−34%) |
| Gunfight: 4 jets, 10 min, guns | 61,218 B | 29,900 B (−51%) | 32,672 B (−47%) |
| Lobby: 16 jets, 10 min, guns | 244,644 B | 124,947 B (−49%) | 135,884 B (−44%) |

So the default 50,000-byte save budget would hold about 32 minutes of 4 jets flying instead of 18, or 16 minutes of a 4-jet gunfight instead of 8. A share takes half as long to send.

The changes, biggest first:

1. **Rotation as yaw, pitch and roll in 1/512 turns** (0.7° steps) instead of a quaternion's 4 components in 1/256 steps: 3 channels instead of 4, and each moves less. About −18% on its own.
2. **Entropy coding** with an adaptive binary range coder (LZMA's) instead of 16-value blocks at one bit width: −14% on today's residuals, more on the better ones below.
3. **Prediction by time, not by index:** kept frames are unevenly spaced, so a straight line through the last two should use their times. Frame times shrink from 124 bytes to 11, and positions and rotations from about 11 KB each to under 10.
4. **Position from the nose and the speed:** the last position, moved along the average of the two frames' noses at their speeds for the time between them. The decoder reads rotation and speed first.
5. **Bullets:** within one check, bullets from a gun lie on a line, so each one's position comes from the two before it along that line. A bullet's death time counted from its spawn instead of its sample, since most live exactly their full lifetime. Velocity in 4 m/s steps and position in 2 m (they're spread by several m/s anyway). Hits in 4 m and 1/20 s, against their 10 m radius.
6. **Speed in 2 m/s.**

Loosening the tolerances is a separate lever: 3 m and 3° takes the dogfight from 15.4 to 12.7 KB, and 5 m and 4° to 10.9 KB. On the table at 1:12,500, 5 m is 0.4 mm; in Tacview it's visible up close.

## The decoder's cost in Udon

Measured headless in Udon (Unity 6, the scratch project): decoding the gunfight's 61,471 values, all changes in, five runs each, every decoder checked against the values' checksum.

| Decoder | Bytes | Udon time |
|---|---|---|
| Today's blocks of 16 | 48,357 | 122 to 126 ms |
| Huffman bit lengths, rest plain | 32,051 | 135 to 146 ms |
| Range coder, first version | 29,675 | 584 to 635 ms |
| Range coder, inlined | 29,675 | 414 to 423 ms |
| **Range coder, bit length as one symbol** | 29,621 | 354 to 361 ms |
| Range coder, bit length as one symbol, the rest plain | 30,913 | 279 to 293 ms |

What made the range coder faster:

- **Inlining** (−30%): the bit decoding, byte input and renormalizing written into the one loop instead of three method calls per decision, probabilities kept as `uint` so nothing is cast, and the input padded with zero bytes so it needs no bounds check.
- **Plain bits in groups** of up to 16, coded with one division each, so the decoder reads a group at once instead of a bit at a time. The encoder has to group them the same way, so this is part of the format. It costs nothing in size.
- **The bit length as one symbol** (−15% more, the same size): each value's bit length comes from an adaptive frequency table per channel, with one division and a short search, instead of a unary run of about five binary decisions. The table adds 24 to a symbol each time it's seen, and halves when its total passes 65,536.
- **The top bits under the leading one** stay adaptive. Three cost about 80 ms of the 358. Two keep nearly all the size (within 0.1 to 0.8%); one costs 1.5 to 3%, and none 4 to 6% for 280 ms.

So the range coder decodes the gunfight in about 360 ms, 2.9 times today's blocks, down from 4.8. Sliced at 2 ms a frame like today's reader, that's about 180 frames, 2 to 3 seconds. The 16-jet lobby would take about 1.4 s of Udon. Encoding does the same work the other way.

**Huffman bit lengths** decode within 10% of today's blocks, at 8% more bytes than the range coder. Each value's bit length is looked up in a 4,096-entry table per channel, from the next 12 bits, then its other bits are read as they are. It keeps 86 to 91% of the range coder's gain. Its tables cost about 130 bytes, which only shows on a very short recording like the sample log.

### Zipped

Each whole file, header included, raw and then through Deflate (what ZIP uses) and Brotli, with all the other changes in:

| Recording | Huffman lengths: raw → Deflate (Brotli) | Range coder: raw → Deflate (Brotli) |
|---|---|---|
| Sample log | 1,010 → 524 (529) | 525 → 516 (508) |
| Dogfight | 17,015 → 16,352 (16,246) | 15,391 → 15,324 (15,299) |
| Parked half | 9,353 → 8,817 (8,773) | 8,368 → 8,302 (8,283) |
| Gunfight | 32,672 → 31,231 (30,979) | 29,900 → 29,837 (29,802) |
| Lobby | 135,884 → 131,198 (129,425) | 124,947 → 124,474 (124,952) |

The range coder's output is already as dense as it gets, so zipping it saves under 1%. Huffman's output zips by 3 to 5%, because each code is a whole number of bits, and on a tiny recording because its tables compress. That narrows the gap from about 10% to 4 to 6%, but zipped Huffman is still bigger than the range coder's output, zipped or not. Zipping on top of Huffman would need a Deflate decoder in Udon as well, so it isn't worth it. If VRChat zips player data before counting it, the range coder's lead in the budget is 4 to 6%. The longest Huffman code in the corpus is 12 bits, well inside the tables' 15.

## What didn't help

- **General-purpose compressors on today's bytes:** Deflate saves 5%, Brotli at its best 6%. Bit-packed data has no repeated byte patterns for them to find. On the same residuals as plain bytes, Brotli matches the range coder, but its decoder is far bigger.
- **ZIP, or anything else, in a shader:** decoding any entropy coder is one long sequential chain, so a GPU only helps if the data is split into many independent streams, and then each stream codes worse. The gains come from predicting better, which is cheap. The range decoder's few seconds of sliced Udon don't need a GPU. If decoding ever has to be faster, the part worth moving to a shader is rebuilding every frame from the kept ones, which is the reader's other big cost and runs fully in parallel.
- **Yaw and pitch from the path,** on the idea that the nose points where the jet goes: worse, by 7% on the dogfight, because the angle of attack in turns is larger than what's left after predicting by time.
- **Rotation from the turn rate** (a quaternion carried on at the last turn's rate): only 1%. Euler angles by time do better.
- **Contexts from the last residual's size** in the range coder: slightly worse, because the models split and learn more slowly.
- **Blocks of 8 or 32 instead of 16,** and adaptive Rice: within a few percent of today either way.
- **Dropping speed:** worse, since position prediction needs it. Speed in 2 m/s saves 1 to 2%.
- **Position in 2 m:** worse, because the same tolerance then keeps more frames.
- **A longer gap than 32 frames between kept frames:** no change; the tolerance stops it first.

## How it was measured

- **The lab** (in the session's scratchpad, `compression/`) rebuilds the compact format's streams with the same quantizing and frame thinning as the converter's `Compact`, and today's block coder on them gives exactly `Compact.Encode`'s size for every recording. The range coder decodes back to the same values.
- **The corpus** is mostly synthetic. The only real recording is the sample log, which is short and parked. The dogfights fly a random walk of pitch, yaw and roll rates with 0.3 m of noise, and their velocity lags the nose by 0.6 s, so turns have an angle of attack. The guns fire bursts of 0.5 to 2 s every 15 to 45 s at 100 rounds a second, a quarter recorded, checked every 0.2 s like `TV_ParticleBulletSource`, with 4 m/s of spread. 15% of recorded bullets hit something.
- **What synthetic data can't settle:** real SaccFlight flight is smoother than a random walk, so prediction should gain more on it, not less. Real hits come from every bullet, not just recorded ones, so there are about four times more hits than in the corpus, and they cluster on targets; hits may matter more than they do here. A real dogfight log (Testing.md, the SaccFlight section) would settle both.
- **VRChat's limit** counts player data's compressed size. Deflate saves only 5% on today's bytes, so if VRChat compresses with something like it, today's recordings use nearly their full size, and these gains carry over to the budget.

## Built

Version 3 is the plan above, in the converter (`Compact`, `CompactCoding`, with versions 1 and 2 still read by `CompactV2`) and in Udon (`TV_CompactWriter`, `TV_CompactReader`, version 3 only):

- Yaw, pitch and roll in 1/512 turns, unwrapped; the reader builds the quaternion with `Quaternion.Euler`.
- Every prediction is in integers, the nose step through a 129-entry quarter-sine table, so the C# and Udon writers and readers agree exactly. The Udon reader rebuilds the C# writer's files to the same frames, 0 mm apart, in both coders.
- Both coders, chosen by the header's coder field: the range coder by default, with each bit length as one adaptive symbol, two adaptive bits under it and the rest plain in groups of up to 16; or Huffman bit lengths, with a 9-bit lookup table per context in the Udon reader.
- Bullets sorted by sample time and then age, positions along the stream, death from spawn, and the coarser units. The tolerances are unchanged.

Measured headless on Unity 6, the harness's 10-minute dogfight of 4 jets went from 27.0 to 9.0 KB. The Udon writer takes about 950 ms in all and the reader 580 ms, against 400 and 140 ms in version 2, both sliced at 2 ms a frame. The converter tests' dogfight, whose velocity doesn't lag the nose, went from 27.0 to 11.6 KB.

## Version 8, rotations and positions apart

A frame used to be kept when either its rotation or its position couldn't be rebuilt without it, with both. Version 8 keeps each on frames of its own. Measured on the same flights as version 7 below, with the same tolerances:

| | Bytes |
|---|---|
| Version 7 | 107,548 |
| **Version 8** | **99,048 (−7.9%)** |
| + starting from statistics trained on it, tested on recordings it wasn't trained on | 98,627 (−8.3%) |
| + the nose followed through the kept rotations between two positions | 99,190 (−7.8%) |

- The worst error is 2.57 m and 2.46°, as before. The two VRChat recordings went from 4,041 to 3,927 bytes; the shorter one, 601 bytes, got 6 bytes bigger, since a track now has two counts.
- Guided weapons, stood in for by 424 stretches of 15 s of those flights: 112.9 to 107.5 bytes each (−4.8%).
- **Left out:** the trained statistics, since a reader would need both versions' tables for 0.4%, and following the nose, which is no smaller.
- **Speed:** the harness's 10-minute dogfight of 4 jets encodes in 573 and 788 ms in two runs and decodes in 212 and 266 ms, against 789 to 1,200 and 330 to 590 ms for version 7 in three. Those are separate runs on a busy machine, so it's no slower, and not more than that.
- **Tested:** the C# and Udon readers read each other's version 8 files to the same positions, 0 mm apart, in both coders, with guns, weapons and telemetry. The Udon reader still reads versions 3 to 7, and the converter 1 to 7.

## Version 7, measured on real flights

The corpus above was nearly all synthetic. Version 7 comes from going through a list of compression techniques and measuring each on real flying: 35 three-minute stretches of DCS dogfights from Tacview files, resampled to the recorder's 4 frames a second, plus two recordings made in VRChat, 110 flights in all. The tolerances are the same 2 m and 2°.

| | Bytes |
|---|---|
| Version 6 | 140,205 |
| + the drift in the position guess | 120,146 (−14.3%) |
| + taking out kept frames that aren't needed | 111,236 (−20.7%) |
| + texts by number, trained statistics, event times in 0.01 s: **version 7** | **107,548 (−23.3%)** |

The two VRChat recordings went from 4,745 to 4,041 bytes, and the worst error over everything is 2.57 m and 2.48° against the recorded flight, quantizing included.

- **The drift:** the nose and speed say where the next kept position should be, but a jet flies where its nose isn't, by its angle of attack and the wind. So the guess also carries on how fast the last one was off. Synthetic flights without much angle of attack don't gain from it.
- **Taking out kept frames:** the greedy pass guesses its tangents, so some frames it keeps aren't needed once the rest are known. Afterwards, one pass takes each out if the tolerance holds without it, or swaps two for the one halfway between. It looks at 2 to 3 frames per recorded frame. Encoding isn't slower in Udon, since there's less left to code: 655 to 886 ms against 810 to 1,125 ms for the 10-minute gunfight of 4 jets, in separate runs. Trying every place between the two, and more passes, gets 1% more for twice the work.
- **Texts by number:** each text is written once, header and all. A symbol table, in short.
- **Trained statistics:** the range coder's tables for the tracks start from what they usually are, instead of flat. It's what a trained zstd dictionary does, and it matters for short recordings: 5 to 7% on the smallest real one, under 1% on the rest.

How the rest of the list came out:

| Technique | Here |
|---|---|
| Fixed-point quantization | Since version 1. Tacview itself truncates times to 0.01 s, which is what frames and, from version 7, events have |
| Columns per object and field, delta of delta, zigzag | Since version 3: each field's residuals together, delta of delta by time. Entropy coded instead of as varints, which would be 95% bigger |
| Zstd, Brotli or Deflate over the result | 1% smaller at most, so nothing for a decoder in Udon. Varints of the same residuals and then Deflate are 9% bigger than our coder, and with Brotli at its best the same size |
| Gorilla, Chimp, Elf, ALP | For floats. Ours are whole numbers before they're coded, so there's nothing for them to do |
| Douglas-Peucker, BQS, dead reckoning | Error-bounded thinning with straight lines. Ours does that with the curve the player draws, so it needs fewer points for the same error |
| PILOT-C | Uses the physics of motion. The nose, speed and drift guess is that, for what we keep |
| A trained dictionary | The trained statistics |
| Interned strings | Texts by number |

Tried and left out: adapting faster (0.6% more), contexts by how long the gap was (under 0.2%), the drift turned with the aircraft (2% more, for matrix work on every kept frame), and less of the rotation's line (0.2%).

One thing was left that pays: keeping rotation and position at their own frames. That's version 8.
