# Packed rating blobs (layout 1)

`chart_ratings.main_blob`, `chart_ratings.skill_blob`, and `plays.chart_skillsets` store deterministic
bit-packed ratings on the 0.50x to 2.00x speed grid (31 speeds in 0.05x steps, index `0` to `30`).
Multi-byte integers are little-endian. Bits inside a packed column are written highest bit first
(MSB-first) and padded with zero bits to a whole byte.

Version history is tracked in [docs/versions/rating-blob.md](../versions/rating-blob.md).

## Quantization

- `main_blob` and `skill_blob` store ratings in thousandths: `q = floor(value * 1000 + 1e-8)`,
  constrained to `0..1,048,575` (20 bits). Truncating `floor(q / 10) / 100` gives the exact two-decimal
  display value.
- `plays.chart_rating` and `plays.chart_skillsets` store ratings at the played speed in `10^-decimals`
  (hundredths for `decimals = 2`), floored to match display truncation.

## Packed column

A column encodes `n` quantized thousandths values `q[0..n-1]`:

- `n = 0`: 0 bytes.
- `n >= 1`:
  1. 4-bit unsigned Golomb-Rice parameter `k` (`0..14`; `0` when `n <= 2`).
  2. 20-bit unsigned `q[0]`.
  3. If `n >= 2`: 22-bit unsigned `zigzag(q[1] - q[0])`.
  4. For each `i = 2..n-1`, compute second difference `d = q[i] - 2*q[i-1] + q[i-2]` and
     `z = zigzag(d)`:
     - If `(z >> k) < 12`: write `(z >> k)` one-bits, one zero-bit, then the low `k` bits of `z`.
     - Otherwise: write twelve one-bits (`0xFFF`), then `z` in 26 bits.
  5. Pad the final byte with `0` to `7` zero-bits.

`zigzag(x)` maps signed `x` to `(x << 1) ^ (x >> 63)`. The encoder selects the smallest `k` in `0..14`
minimizing the encoded bit count. Decoders reject `k > 14`, `n <= 2` with `k != 0`, escape encodings
whose `(z >> k) < 12`, non-zero padding bits, out-of-range reconstructed values, and trailing bytes.

## `main_blob`

| Offset | Type | Meaning |
| :--- | :--- | :--- |
| `0` | `u8` | Layout identifier: `1` |
| `1` | `u8` | Bits `0..1`: state (`0` = rated, `1` = failed, `2` = unsupported). Bit `2` (`0x04`): `unrated_mask` follows. Bit `3` (`0x08`): `failed_speed_mask` follows. Bits `4..7`: `0`. |
| `2` | `u32` | Only when state = `0`: `present_mask` (bit `i` = speed `0.50 + 0.05 * i` calculated; bit `31` = `0`). |
| `+4` | `u32` | Optional (bit `2` set): `unrated_mask`, non-zero subset of `present_mask`. |
| `+4` | `u32` | Optional (bit `3` set): `failed_speed_mask`, non-zero subset of `present_mask`, disjoint from `unrated_mask`. |
| rest | bytes | Only when state = `0`: packed column for `popcount(present_mask & ~unrated_mask & ~failed_speed_mask)` values in ascending speed order. |

Failed (`01 01`) and unsupported (`01 02`) sentinels are 2 bytes with no masks or columns.

## `skill_blob`

`NULL` when no calculator slot has a positive value. When non-null (`popcount(rated_mask) > 0`):

1. `u16` `slot_mask` (non-zero; bit `s` = slot `s` in `rating_calculators.slots` order is present).
2. For each set bit `s` in ascending order: unsigned LEB128 byte length of the column, followed by that
   many bytes encoding a packed column of `popcount(rated_mask)` thousandths values with at least one
   positive value.

## `plays.chart_skillsets`

`NULL` when no calculator slot has a positive value. When non-null:

1. `u16` `slot_mask` (non-zero; bit `s` = slot `s` in the play's `rating_calc_key` calculator's `slots` order).
2. For each set bit `s` in ascending order: positive unsigned canonical LEB128 varint giving the slot
   value at the played speed in `10^-decimals`.
