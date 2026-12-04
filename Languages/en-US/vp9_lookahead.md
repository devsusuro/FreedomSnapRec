**Lookahead frames**
Good mode supports 0–25 future frames. Analysis may improve compression but increases buffering, memory use and possibly startup/finalization delay.
Realtime mode always uses zero and disables the control, retaining the Good-mode preference. Nonzero lookahead also enables alternate reference frames.

File: vp9_lookahead.md
