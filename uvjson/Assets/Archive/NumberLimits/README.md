# Archived forms of the checks for whole-number limits

Not part of the package: kept for reference. All of them give the same results as the code that is used; only the speed and the place of the work differ.
What is used: `JsonSchemaLeaves.ParseNumber`, `ParseLong`, `ParseUnsigned`. MB/s, best of the runs, two copies of the new code and of the old one.

## Dispatcher.patch.txt (applies to `a17c10e`)

One small function for all numbers that aren't a `long`, which goes on to `ParseDecimal` or `ParseUnsigned`. The idea: the walk keeps exactly its old code, so
that no other number pays for `ulong`. It did (same instructions), but the function isn't free:

- x64: seven parameters, three of them on the stack. Burst jumps to one of the two and really calls the other, copying the stack arguments.
- ARM64: both are jumps, still slower.

| UTF-8 | Desktop, dispatcher / used | A78 | A75 | A55 (11T) |
|---|---|---|---|---|
| Decimals of two places, with limits | 445 / 474 | 305 / 314 | 80 / 82 | 56 / 58-59 |
| Decimals | 1096 / 1116-1136 | 876 / 882-889 | 276 / 287-288 | 184 / 192-193 |
| `ulong` of up to 4 digits | 578 / 605-607 | 450 / 467 | 128 / 131-136 | 72 / 75-77 |

Used instead (2026-12-27): the test where the function is called, one `test` and one jump.

## OneTestForPlainLongs.patch.txt (applies to the commit that added this folder)

`IsAnyLong`: "a `long` without limits" in one comparison, before anything else, so that this path has one branch less. The reason to try: with the faster
limits, long numbers without limits had become 3-5% slower on the desktop.

| Desktop | Without the speed-up | Used | One test |
|---|---|---|---|
| Full-range `long`, UTF-8 | 2383-2390 | 2248-2270 | 2048-2110 |
| Full-range `long`, UTF-16 | 4173-4220 | 4032-4070 | 4317-4339 |
| Up to 4 digits, UTF-8 | 674-692 | 680-681 | 696-705 |
| Up to 4 digits, UTF-16 | 1301-1360 | 1289-1303 | 1384-1392 |
| `ulong` and decimals, UTF-16 | | | up to 5% slower than used |

Better in UTF-16 and on short numbers, but 7-10% worse than the used form on long numbers in UTF-8, the main input. The code of that path is shorter in both, so it is
probably about where the code lands. Not measured on phones (2026-12-27).

## FillLimitsWhileLoading.patch.txt (applies to the commit that added this folder)

One comparison checks both limits only if a limit that isn't set is stored as the end of the `long` range. Schemas stored by version 0.1.1 have a zero there. This
patch corrects them in `NativeJsonSchema`'s constructor, so that no version number has to change.

Dropped on the user's request (2026-12-27): the import can do it once, instead of every load going over all nodes. The importer and the stored format got a
new version, and an old AssetBundle logs an error, as before when the format changed. Correct (tested with such a schema), its cost wasn't measured.
