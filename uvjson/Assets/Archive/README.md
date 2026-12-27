# Archive: what was tried and not kept

Not part of the package (`Assets/root`), not compiled: read this before trying to make something faster, so that nothing is measured twice. Ideas whose
code still exists have a folder with a README and the code (`.txt`); the others are in the tables below.

How to add one: a folder (or a row here if there is no code worth keeping), with what it was, the numbers, why it was dropped, the date, and the
commit that its patch applies to (`git apply --ignore-whitespace <patch>`).

| Folder | Idea | Dropped because |
|---|---|---|
| [NumberLimits](NumberLimits/README.md) | Three forms of the checks for `long` and `ulong` limits | Other numbers got 3-13% slower, or work while loading that the import can do |
| [BlockSchemaParser](BlockSchemaParser/README.md) | The schema compiler on top of stage 1's token positions | No faster, 200 lines more |

Unless a row says otherwise: i5-11400F, AVX2, Editor (Burst JIT), best of several runs. "A78" is the Xiaomi 11T's fast core, "A75" the 15C's, "A55" the
slow cores of both. A single row can move by 5%, on the A78 by 15%, only because the code landed somewhere else: compare two copies of every version.

## Stage 1: characters to token positions

| Idea | Measured | Date |
|---|---|---|
| Two blocks per loop, as simdjson does | Stage 1 +9-12%, but small documents 60 -> 83 ns. One block ahead (what is used) has most of the gain and costs small documents nothing | 2026-11-30 |
| The position table on every block instead of only dense ones | Sparse blocks 4.3-5.0 ns instead of 2.5-4.2 (AVX2), 6.5-7.5 (SSE4.1) | 2026-11-30 |
| 16 positions written without a branch at 8 | 5.1-5.4 ns per block, worse on every input | 2026-11-30 |
| The dense path in a function of its own | Dense input lower (nested 4.12 instead of 4.5-4.8 GB/s), whole numbers down to 0.97 GB/s | 2026-11-30 |
| The position broadcast for each byte instead of carried in a vector | No better | 2026-11-30 |
| `EscapeErrors` not inlined | Strings the same, Monkey's stage 1 21% slower | 2026-11-30 |
| Prefetching without a check for the end of the input | Whole numbers 1.40 -> 0.97 GB/s, small documents 79 -> 94 ns. With the check it is an opt-in of the package | 2026-11-30 |
| ARM: `rbit` once per block, then `clz` (patch `rev` of `docs/dev/DeviceCheck/prepare_variants.py`) | No gain | 2026-12-24 |
| ARM: the dense path above 12 positions instead of 24 (patch `flat12`) | Up to 10% slower at medium density | 2026-12-24 |

## Stage 2: structure and schema

| Idea | Measured | Date |
|---|---|---|
| Walking the masks of each block instead of a window of positions (`JsonStructuralMaskSource`) | Better only where nearly every character is a token (nested 0.50 against 0.42 GB/s, short strings 1.37 against 1.21), worse on text (non-ASCII 3.00 against 4.01) | 2026-11-30 |
| Everything inlined into the schema walk | Monkey 7% slower than the single-pass validator: too few registers | 2026-11-30 |
| Number parsing in a function of its own | Arrays of integers lost all of their 23% gain over the single-pass validator | 2026-11-30 |
| `SkipString` inlined in the single-pass validator | Arrays of integers 31% slower | 2026-11-29 |
| ARM: the next token fetched first for whole numbers in a schema | 4-8% slower (it pays for decimals) | 2026-12-24 |
| x86: the next token fetched first for numbers | 2-9% slower | 2026-12-24 |
| `#any`: a jump from the type mismatch into skip mode | The walk grew from 2,181 to 2,770 ARM instructions; A55 3-4%, A78 2% slower. A call in between wasn't enough | 2026-12-26 |
| `MatchKey`: one branch for `#unique` and `#any` together, or none | No better | 2026-12-26 |
| Nodes of 32 bytes instead of 24 | Integers +4%, short strings -2%, records nothing, for a third more memory | 2026-12-24 |

## Keys

| Idea | Measured | Date |
|---|---|---|
| Comparing a key with up to 16 properties one after the other | Shuffled keys -24%: nobody can predict where the loop ends | 2026-12-24 |
| Comparing it with all of them, without a branch | Shuffled keys -21% | 2026-12-24 |
| The key table without predicting the next property first | Keys in order -17% | 2026-12-24 |
| The key table inlined | ARM: keys in order 4-10% slower | 2026-12-24 |
| The key table only for objects above a size | A78 +17% on undeclared keys, A55 -13% on small shuffled objects | 2026-12-24 |
| ARM: comparing keys with NEON | No gain | 2026-12-24 |

## Duplicate keys and `#unique`

| Idea | Measured | Date |
|---|---|---|
| Remembering objects, first form: no limit on misses, the outermost object too | Up to 28% slower on objects that begin alike and then differ | 2026-12-25 |
| Finding the remembered object by depth instead of by first key | 18% of twitter's keys found instead of 90% | 2026-12-25 |
| A limit of 32 keys per remembered object | 45% found | 2026-12-25 |
| Giving up on a first key once over half of its objects differed | twitter's gain fell from 15% to 4%. It is three in four now | 2026-12-25 |
| A hash of one multiplication, a vector test for backslashes | No gain (desktop only) | 2026-12-25 |
| Tags for scopes of more than 16 values too | `#unique` strings 5% slower on the desktop, 1-3% on the 11T | 2026-12-25 |
| Comparing directly up to 8 or 32 values instead of 16 | Within 5% | 2026-12-24 |

## Strings and whitespace

| Idea | Measured | Date |
|---|---|---|
| ARM: NEON windows for the length of strings of up to 16 characters | 6-10% slower than 8 bytes at a time | 2026-12-24 |
| Whitespace 8 bytes at a time in the single-pass validators | Short indented documents 20-34% slower | 2026-12-24 |

## Numbers

| Idea | Measured | Date |
|---|---|---|
| ARM: the digit window for every number (patch `window`) | A75: small integers 24% slower than a loop | 2026-12-24 |
| ARM: trying the path for short numbers first, without knowing the length | Long numbers 10-20% slower | 2026-12-24 |
| `ulong`, first form: 8 digits at a time through `Int64Parser`, the checks one after the other | 291 instructions with 8 saved registers (x64), against 117 with 4. Not timed | 2026-12-27 |
| A public `JsonNumberOptions.Unsigned` next to `WholeNumber` | Not built: every number would have paid for the second flag. It is a private bit instead of `WholeNumber` | 2026-12-27 |

## Schema import

| Idea | Measured | Date |
|---|---|---|
| Finding names inside other names with a suffix sort | 1.8 MB schema: 4.6 ms against 0.5 | 2026-12-25 |
| `NativeHashMap`s, an allocation and a sort per object | 1.8 MB schema: 11.3 ms against 5.3 with tables that are kept | 2026-12-25 |
| Starting the compiler with `IJob.Run`, with a `[NoAlias]` pointer to the job, or on a local copy of the job | 1.5 MB schema: 4.4 ms, all three the same, against 3.6 with a plain pointer | 2026-12-27 |

## Considered, not built

| Idea | Why not | Date |
|---|---|---|
| A native C++ core (carry-less multiplication, AVX-512) | Would help stage 1 only and needs a build per platform; the user: stay with Burst for now | 2026-11-30 |
| AVX-512 | Burst has none, up to 2.0; phones neither | 2026-12-26 |
| Tests without code coverage in CI, by a script | Test time 379 -> 220 s. Removed while looking for the crash of Unity 6000.6 on Linux, which it didn't cause: could come back | 2026-12-26 |
