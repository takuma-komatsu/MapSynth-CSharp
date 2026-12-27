// SPDX-License-Identifier: MPL-2.0
// Compile against the pinned upstream rlib. No image files are inputs.
use mapsynth::{material::{Material, to_srgb}, rng::{Rng, hash2}, noise};
use std::{fs::File, io::{BufWriter, Write}, time::Instant, hint::black_box};

const NAMES: [&str; 4] = ["bark", "rock_face", "forest_floor", "mud_leaves"];

fn generate(name: &str, n: usize, seed: u64) -> Material {
    match name {
        "gravel" => mapsynth::ground::grow(&mapsynth::ground::gravel(seed), n),
        "grass" => mapsynth::ground::grow(&mapsynth::ground::grass(seed), n),
        "sand" => mapsynth::ground::grow(&mapsynth::ground::sand(seed), n),
        "leaves" => mapsynth::ground::grow(&mapsynth::ground::leaves(seed), n),
        "weathered" => {
            let mut m = mapsynth::bark::grow(&mapsynth::bark::BarkParams {
                seed, moss: 0.8, knots: 7.0, shards: 3.0, ridge: 0.002, ..Default::default()
            }, n);
            mapsynth::preset::Finish { patina_amp: 0.15, patina_cover: 0.4, grit: 0.1,
                ..Default::default() }.apply(&mut m, seed);
            m
        }
        _ => mapsynth::grow(name, n, seed).unwrap(),
    }
}

fn save(dir: &str, name: &str, n: usize, seed: u64) {
    let m = generate(name, n, seed);
    let mut out = BufWriter::new(File::create(format!("{dir}/{name}-{n}-{seed}.bin")).unwrap());
    for v in std::iter::once(&m.size_m).chain(m.albedo.iter().flatten()).chain(&m.height.d).chain(&m.rough.d) {
        out.write_all(&v.to_le_bytes()).unwrap();
    }
    let byte = |f: f32| (f.clamp(0., 1.) * 255. + 0.5) as u8;
    for &c in &m.albedo {
        out.write_all(&c.map(|v| byte(to_srgb(v)))).unwrap();
    }
    for c in m.normals() {
        out.write_all(&c.map(|v| byte(v * 0.5 + 0.5))).unwrap();
    }
    for &v in m.rough.d.iter().chain(&m.height.normalized().d) {
        out.write_all(&[byte(v)]).unwrap();
    }
    println!("{name} {n} {seed}");
}

fn main() {
    let arg = std::env::args().nth(1).unwrap();
    if arg == "bench" {
        println!("available parallelism {}", std::thread::available_parallelism().unwrap());
        for name in NAMES {
            black_box(generate(name, 256, 42));
            for _ in 0..5 {
                let t = Instant::now();
                let m = generate(name, 256, 42);
                let ms = t.elapsed().as_secs_f64() * 1000.;
                black_box(m);
                println!("{name} {ms:.3}");
            }
        }
        return;
    }
    std::fs::create_dir_all(&arg).unwrap();
    let mut out = File::create(format!("{arg}/vectors.txt")).unwrap();
    for seed in [0, 42, u64::MAX] {
        let mut r = Rng::new(seed);
        for x in [-2147483647, -19, 0, 13, 2147483647] {
            let y = -x;
            let c = noise::worley(x as f32 / 1e8, -0.875, 3, 5, 1., 1., 0.9, seed as u32);
            writeln!(out, "{seed} {x} {} {} {} {} {}", r.next_u64(), hash2(x, y, seed as u32),
                c.id, c.f1, noise::fbm(-0.25, 1.125, 7, 5, 0.6, seed as u32)).unwrap();
        }
    }
    for name in NAMES {
        for (n, seed) in [(32, 0), (79, u64::MAX), (256, 42), (512, 7), (1024, 0x1234_5678_9abc_def0)] {
            save(&arg, name, n, seed);
        }
    }
    for name in ["gravel", "grass", "sand", "leaves", "weathered"] {
        save(&arg, name, 96, 123);
    }
}
