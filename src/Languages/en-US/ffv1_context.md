**Context model**
Selects how much surrounding pixel information is modeled during compression.
- **Small context (0)**: the existing, smaller model.
- **Large context (1)**: a larger model. It may improve compression depending on content, with additional memory and computation. Small contexts may compress better when the frame is divided into many slices.
Changing the context model preserves lossless reconstruction of the stored samples.

File: ffv1_context.md
