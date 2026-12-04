**Minimum background ratio**

The required share of similar colors across the entire outer perimeter, counting each corner once. Range: 10–100%.

For example, at 50%, gray is considered the background when gray and similar colors occupy at least half of all outer-edge pixels. The Color tolerance setting controls which colors are similar.

If several candidates qualify, the most prevalent candidate wins. This ratio only determines the background color. Cropping still removes only complete background rows and columns. Edges touched by artwork remain. If no candidate qualifies or the whole image is background, the original is kept.

Lower thresholds accept more background candidates, but increase the chance of mistaking image content for background.

File: screenshot_crop_ratio.md
