use std::collections::VecDeque;

const STEPS: [i32; 89] = [
    7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66,
    73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449,
    494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272,
    2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493,
    10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
];
const INDICES: [i32; 8] = [-1, -1, -1, -1, 2, 4, 6, 8];

pub struct Decoder {
    predictor: i32,
    index: i32,
    pending_sync: Option<(i32, i32)>,
    bytes: VecDeque<u8>,
    frame_size: usize,
    gain: f64,
    previous_input: Option<f64>,
    previous_output: f64,
}

impl Decoder {
    pub fn new(gain_db: f32, frame_size: usize) -> Self {
        let gain_db = if gain_db.is_finite() {
            gain_db.clamp(-24.0, 24.0)
        } else {
            0.0
        };
        Self {
            predictor: 0,
            index: 0,
            pending_sync: None,
            bytes: VecDeque::new(),
            frame_size,
            gain: 10_f64.powf(gain_db as f64 / 20.0),
            previous_input: None,
            previous_output: 0.0,
        }
    }

    pub fn reset(&mut self) {
        self.predictor = 0;
        self.index = 0;
        self.pending_sync = None;
        self.bytes.clear();
        self.previous_input = None;
        self.previous_output = 0.0;
    }

    pub fn sync(&mut self, predictor: i16, step_index: u8) {
        self.pending_sync = Some((predictor as i32, i32::from(step_index).min(88)));
    }

    pub fn decode(&mut self, bytes: &[u8]) -> Vec<i16> {
        if self.frame_size == 0 {
            return Vec::new();
        }
        self.bytes.extend(bytes);
        let mut output =
            Vec::with_capacity(self.bytes.len() / self.frame_size * self.frame_size * 2);
        while self.bytes.len() >= self.frame_size {
            if let Some((predictor, index)) = self.pending_sync.take() {
                self.predictor = predictor;
                self.index = index;
                self.previous_input = None;
                self.previous_output = 0.0;
            }
            let mut frame = Vec::with_capacity(self.frame_size * 2);
            for _ in 0..self.frame_size {
                let byte = self.bytes.pop_front().unwrap();
                frame.push(self.nibble(byte >> 4));
                frame.push(self.nibble(byte & 15));
            }
            let alpha = (-2.0 * std::f64::consts::PI * 20.0 / 16000.0).exp();
            for sample in &mut frame {
                let current = *sample as f64;
                let filtered =
                    current - self.previous_input.unwrap_or(current) + alpha * self.previous_output;
                self.previous_input = Some(current);
                self.previous_output = filtered;
                *sample = filtered.round_ties_even().clamp(-32768.0, 32767.0) as i16;
            }
            for i in 0..frame.len() {
                let value = if i > 0 && i + 1 < frame.len() {
                    (frame[i - 1] as i32 + 2 * frame[i] as i32 + frame[i + 1] as i32) >> 2
                } else {
                    frame[i] as i32
                };
                output.push(
                    (value as f64 * self.gain)
                        .round_ties_even()
                        .clamp(-32768.0, 32767.0) as i16,
                );
            }
        }
        output
    }

    fn nibble(&mut self, nibble: u8) -> i16 {
        let step = STEPS[self.index as usize];
        let mut difference = step >> 3;
        if nibble & 1 != 0 {
            difference += step >> 2;
        }
        if nibble & 2 != 0 {
            difference += step >> 1;
        }
        if nibble & 4 != 0 {
            difference += step;
        }
        self.predictor = (self.predictor
            + if nibble & 8 != 0 {
                -difference
            } else {
                difference
            })
        .clamp(-32768, 32767);
        self.index = (self.index + INDICES[(nibble & 7) as usize]).clamp(0, 88);
        self.predictor as i16
    }
}

#[cfg(windows)]
mod output;
#[cfg(windows)]
pub use output::Output;

#[cfg(test)]
mod tests {
    use super::Decoder;

    #[test]
    fn fragmented_frames_are_identical() {
        let input = [0x12, 0x34, 0xfe, 0xdc, 0x08, 0x17];
        let mut a = Decoder::new(10.0, 3);
        let mut b = Decoder::new(10.0, 3);
        let expected = a.decode(&input);
        assert!(b.decode(&input[..2]).is_empty());
        let mut got = b.decode(&input[2..4]);
        got.extend(b.decode(&input[4..]));
        assert_eq!(got, expected);
        assert_eq!(got.len(), 12);
    }

    #[test]
    fn reset_and_sync_are_applied_at_next_frame() {
        let mut a = Decoder::new(0.0, 2);
        a.decode(&[0x12]);
        a.sync(1200, 16);
        let result = a.decode(&[0x34]);
        let mut b = Decoder::new(0.0, 2);
        b.sync(1200, 16);
        assert_eq!(result, b.decode(&[0x12, 0x34]));
        a.reset();
        let mut clean = Decoder::new(0.0, 2);
        assert_eq!(a.decode(&[0xff, 0x01]), clean.decode(&[0xff, 0x01]));
    }

    #[test]
    fn matches_python_protocol_fixtures() {
        let mut decoder = Decoder::new(10.0, 6);
        assert_eq!(
            decoder.decode(&[0x12, 0x34, 0xfe, 0xdc, 0x08, 0x17]),
            [0, 9, 22, 25, -19, -114, -256, -373, -408, -392, -300, -85],
        );
        decoder.reset();
        assert_eq!(
            decoder.decode(&[0xff, 0xff, 0xff, 0x00, 0x00, 0x00]),
            [0, -123, -351, -844, -1907, -3052, -3320, -3036, -2776, -2539, -2324, -2125],
        );
        let mut sync = Decoder::new(0.0, 2);
        sync.sync(1200, 16);
        assert_eq!(sync.decode(&[0x12, 0x34]), [0, 19, 43, 70]);
    }
}
