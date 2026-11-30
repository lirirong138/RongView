use std::io::{self, Read, Write};
use std::sync::Arc;

use resvg::{tiny_skia, usvg};

const MAX_SVG_BYTES: u64 = 32 * 1024 * 1024;
const MAX_RASTER_EDGE: f64 = 8192.0;
const MAX_RASTER_PIXELS: f64 = 16_777_216.0;

fn main() {
    if let Err(error) = render() {
        eprintln!("{error}");
        std::process::exit(1);
    }
}

fn render() -> Result<(), Box<dyn std::error::Error>> {
    let mut arguments = std::env::args().skip(1);
    let max_dimension: u32 = arguments.next().ok_or("missing preview size")?.parse()?;
    let upscale = arguments.next().as_deref() == Some("upscale");
    let mut input = Vec::new();
    io::stdin()
        .lock()
        .take(MAX_SVG_BYTES + 1)
        .read_to_end(&mut input)?;
    if input.len() as u64 > MAX_SVG_BYTES {
        return Err("SVG exceeds the input size limit".into());
    }

    let mut fonts = usvg::fontdb::Database::new();
    fonts.load_system_fonts();
    let options = usvg::Options {
        default_size: tiny_skia::Size::from_wh(300.0, 150.0).unwrap(),
        fontdb: Arc::new(fonts),
        image_href_resolver: usvg::ImageHrefResolver {
            resolve_data: usvg::ImageHrefResolver::default_data_resolver(),
            resolve_string: Box::new(|_, _| None),
        },
        ..usvg::Options::default()
    };
    let utf16_order: Option<fn([u8; 2]) -> u16> = match input.get(..2) {
        Some([0xff, 0xfe]) => Some(u16::from_le_bytes),
        Some([0xfe, 0xff]) => Some(u16::from_be_bytes),
        _ => None,
    };
    let tree = if let Some(decode_unit) = utf16_order {
        if input.len() % 2 != 0 {
            return Err("Invalid UTF-16 SVG".into());
        }
        let units: Vec<_> = input[2..]
            .chunks_exact(2)
            .map(|p| decode_unit([p[0], p[1]]))
            .collect();
        usvg::Tree::from_str(&String::from_utf16(&units)?, &options)?
    } else {
        usvg::Tree::from_data(
            input.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&input),
            &options,
        )?
    };

    let size = tree.size();
    let width = f64::from(size.width());
    let height = f64::from(size.height());
    let longest = width.max(height);
    if longest > f64::from(i32::MAX) {
        return Err("SVG canvas dimensions are too large".into());
    }
    let scale_limit =
        (MAX_RASTER_EDGE / longest).min((MAX_RASTER_PIXELS / (width * height)).sqrt());
    if max_dimension == 0 && scale_limit < 1.0 {
        return Err("SVG exceeds the full-resolution raster size limit".into());
    }
    let mut scale = if max_dimension == 0 {
        1.0
    } else {
        f64::from(max_dimension) / longest
    };
    if !upscale {
        scale = scale.min(1.0);
    }
    scale = scale.min(scale_limit);
    let pixel_width = rounded(width * scale);
    let pixel_height = rounded(height * scale).min(MAX_RASTER_PIXELS as u32 / pixel_width);
    let mut pixels =
        tiny_skia::Pixmap::new(pixel_width, pixel_height).ok_or("could not allocate SVG raster")?;
    resvg::render(
        &tree,
        tiny_skia::Transform::from_scale(scale as f32, scale as f32),
        &mut pixels.as_mut(),
    );

    // Frame header followed by premultiplied BGRA pixels for WPF.
    let mut output = io::stdout().lock();
    for value in [rounded(width), rounded(height), pixel_width, pixel_height] {
        output.write_all(&value.to_le_bytes())?;
    }
    for pixel in pixels.data_mut().chunks_exact_mut(4) {
        pixel.swap(0, 2);
    }
    output.write_all(pixels.data())?;
    Ok(())
}

fn rounded(value: f64) -> u32 {
    value.round().max(1.0) as u32
}
