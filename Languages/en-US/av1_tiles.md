**Tiles and parallelism**
Set horizontal and vertical tile counts. Auto preserves existing behavior. Specifying only one dimension uses one tile in the other. Too many tiles for a small frame can fail validation; reduce the count.
More tiles can help parallel encode/decode, but may reduce compression or even be slower. This does not specify a CPU thread count.
Separate row threading is available for libaom-av1 only. Choose On, Auto or Off. Auto uses the encoder’s own setting. SVT-AV1 and rav1e manage their internal threading.

File: av1_tiles.md
