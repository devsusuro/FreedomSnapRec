**Tile partitioning**
Auto uses the encoder’s own settings. Tiles can improve parallelism but more tiles are not always faster and can reduce compression. This is separate from row threading.
Select 1–64 columns (powers of two) and 1–4 rows. Counts are automatically limited by dimensions, including VP9's minimum tile width. Small frames may use fewer tiles than requested.

File: vp9_tiles.md
