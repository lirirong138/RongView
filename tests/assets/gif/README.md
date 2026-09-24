# GIF regression fixtures

Self-generated 40×30 indexed-color rectangles (transparent index 0) and 24×16 RGB frames; no third-party imagery. PNG expectations were independently rendered with Pillow 12.2, not RongView.

- keep/background/previous.gif: four frames, optimized subrectangles/local palettes, disposal 1/2/3, delays 60/120/80/160 ms, infinite loops. Numbered PNGs are the expected composited frames.
- once/finite/infinite.gif: red/green/blue at 60/80/100 ms; no loop extension / loop=1 / loop=0.
- single.gif: single frame, no animation.

The regression harness compares pixels over two loops and checks real WPF playback separately. Pillow is only used to author fixtures; product and tests run without it.
