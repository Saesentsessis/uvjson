# Archived schema compiler on top of stage 1

Not part of the package: kept for reference. `ParseJsonSchemaJob.cs.txt` is the whole file as it was on 2026-12-25, never committed. It is written against the
package of that day (before the folders of `Runtime/` were sorted and before `#nullable` and `#any`), so it doesn't compile now.

## What it was

The compiler of `.uvjsonschema` texts reads a character at a time. This one takes the positions of all tokens from the validators' stage 1
(`JsonStructuralStream`, 64 characters at a time, a window of positions on the stack) and has a fast path for ordinary properties: a key, a colon, a value tag
and a comma at the next positions. Names with quotes in tags break the positions; from there on it goes back to reading characters.

## Why it was dropped (2026-12-25)

A schema of 1.8 MB (45,000 properties) compiled in 2.99 ms with it and 2.94 without, and nine inputs were within 3%. Reading the text isn't what takes the time:
whitespace costs about 4 of the 65 ns per property. The rest is work per property and object, which better tables made faster instead (11.3 -> 3.1 ms).

`SchemaTagClassifier` (the search for `#ref` and `#anchor` before the import) does use blocks: there it paid.
