use std::error::Error;
use std::fs::File;
use std::io::{self, Read, Write};

use filmcraft_color::{WorkingSpace, srgb_to_linear};
use filmcraft_frame::linear_premul_to_srgb8;
use filmcraft_project::{ParamValue, find_effect};
use filmcraft_render::Image;
use filmcraft_render::blend::{Blend, composite};
use filmcraft_render::effects::{self, FxCtx};
use filmcraft_time::Tick;

fn load_rgba(image: &mut Image, bytes: &[u8], linear: &[f32; 256]) {
    for (pixel, target) in bytes.chunks_exact(4).zip(image.px.chunks_exact_mut(4)) {
        let alpha = f32::from(pixel[3]) / 255.0;
        for channel in 0..3 {
            target[channel] = linear[usize::from(pixel[channel])] * alpha;
        }
        target[3] = alpha;
    }
}

fn main() -> Result<(), Box<dyn Error>> {
    let args: Vec<_> = std::env::args_os().skip(1).collect();
    let [width, height, color, background_path] = args.as_slice() else {
        return Err("Usage: filmcreator-ultra-key WIDTH HEIGHT RRGGBB BACKGROUND_RGBA".into());
    };
    let width: usize = width.to_str().ok_or("Invalid width")?.parse()?;
    let height: usize = height.to_str().ok_or("Invalid height")?.parse()?;
    if !(1..=3840).contains(&width) || !(1..=2160).contains(&height) {
        return Err("Frame dimensions exceed the worker limit".into());
    }
    let color = color.to_str().filter(|value| value.len() == 6).ok_or("Invalid key color")?;
    let rgb = u32::from_str_radix(color, 16)?;
    let key = [16, 8, 0].map(|shift| ((rgb >> shift) & 255u32) as f32 / 255.0);
    let mut effect = find_effect("ultra_key").ok_or("Ultra Key is missing")?.instance();
    effect.params.get_mut("key_color").ok_or("Key color is missing")?.value =
        ParamValue::Color([key[0], key[1], key[2], 1.0]);
    let ctx = FxCtx {
        t: Tick::ZERO,
        px_scale: 1.0,
        seconds: 0.0,
        timecode: "",
        clip_name: "",
        project: None,
        env: None,
        frame_rate: 30.0,
        working: WorkingSpace::Rec709,
    };
    let linear = std::array::from_fn(|i| srgb_to_linear(i as f32 / 255.0));
    let mut bytes = vec![0; width * height * 4];
    let mut background_file = File::open(background_path)?;
    if background_file.metadata()?.len() != bytes.len() as u64 {
        return Err("Unexpected background frame size".into());
    }
    background_file.read_exact(&mut bytes)?;
    drop(background_file);
    let mut background = Image::new(width, height);
    let mut foreground = Image::new(width, height);
    let mut result = Image::new(width, height);
    if result.px.len() != bytes.len() || foreground.px.len() != bytes.len() || background.px.len() != bytes.len() {
        return Err("Could not allocate the working frames".into());
    }
    load_rgba(&mut background, &bytes, &linear);

    let mut input = io::stdin().lock();
    let mut output = io::stdout().lock();
    loop {
        if input.read(&mut bytes[..1])? == 0 {
            break;
        }
        input.read_exact(&mut bytes[1..])?;
        load_rgba(&mut foreground, &bytes, &linear);
        effects::apply(&mut foreground, &effect, &ctx);
        result.px.copy_from_slice(&background.px);
        composite(&mut result, &foreground, 1.0, Blend::Normal);
        for (row, target) in result.px.chunks_exact(width * 4).zip(bytes.chunks_exact_mut(width * 4)) {
            linear_premul_to_srgb8(row, target);
        }
        output.write_all(&bytes)?;
    }
    output.flush()?;
    Ok(())
}
