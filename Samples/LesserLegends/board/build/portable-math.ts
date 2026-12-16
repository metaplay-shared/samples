// Math functions that give the same bits on every machine, for the build's bake of the Sea Chart's ground (packs.ts).
//
// The language leaves Math.sin, Math.exp and the like to the engine, and engines differ: by version, by the C library
// they are built with, and by whether their compiler fuses a multiply and an add. One ulp of difference anywhere in the
// bake changes the pack's bytes, and so its name, and the stale-build test (build.test.ts) would fail on a machine
// whose Node computes differently. JavaScript's own arithmetic (+ - * / and Math.sqrt) is exactly rounded everywhere, so
// these are written in it: ports of fdlibm as FreeBSD's msun and musl have it, accurate to within an ulp or so.
//
// withPortableMath(fn) runs fn with Math's functions replaced by these, including in three.js, which the bake uses to
// build the port's boxes and cylinders. The exponent operator (**) cannot be replaced, so the bake's code uses Math.pow.

// The engine's own, for what these leave to it: infinities and other arguments the bake never gives.
const NATIVE = { atan2: Math.atan2, pow: Math.pow };
const bits = new DataView(new ArrayBuffer(8));
const high = (x: number): number => (bits.setFloat64(0, x), bits.getInt32(0));
function withHigh(x: number, hi: number): number {
  bits.setFloat64(0, x);
  bits.setInt32(0, hi);
  return bits.getFloat64(0);
}
// 2^k, for k from -1022 to 1023.
function pow2(k: number): number {
  bits.setUint32(4, 0);
  bits.setInt32(0, (k + 0x3ff) << 20);
  return bits.getFloat64(0);
}
function scale(y: number, k: number): number {
  if (k > 1023) return y * pow2(1023) * pow2(k - 1023);
  if (k < -1022) return y * pow2(k + 1000) * pow2(-1000);
  return y * pow2(k);
}

// ---- sin and cos: msun's k_sin.c, k_cos.c and the medium case of e_rem_pio2.c
const S1 = -1.66666666666666324348e-1,
  S2 = 8.33333333332248946124e-3,
  S3 = -1.98412698298579493134e-4,
  S4 = 2.75573137070700676789e-6,
  S5 = -2.50507602534068634195e-8,
  S6 = 1.58969099521155010221e-10;
function kernelSin(x: number, y: number, iy: number): number {
  const z = x * x,
    w = z * z,
    r = S2 + z * (S3 + z * S4) + z * w * (S5 + z * S6),
    v = z * x;
  if (iy === 0) return x + v * (S1 + z * r);
  return x - (z * (0.5 * y - v * r) - y - v * S1);
}
const C1 = 4.16666666666666019037e-2,
  C2 = -1.38888888888741095749e-3,
  C3 = 2.48015872894767294178e-5,
  C4 = -2.75573143513906633035e-7,
  C5 = 2.0875723212981748279e-9,
  C6 = -1.13596475577881948265e-11;
function kernelCos(x: number, y: number): number {
  const z = x * x,
    w = z * z,
    r = z * (C1 + z * (C2 + z * C3)) + w * w * (C4 + z * (C5 + z * C6)),
    hz = 0.5 * z,
    v = 1 - hz;
  return v + (1 - v - hz + (z * r - x * y));
}
const TO_INT = 1.5 / Number.EPSILON,
  INV_PIO2 = 6.36619772367581382433e-1,
  PIO2_1 = 1.57079632673412561417,
  PIO2_1T = 6.07710050650619224932e-11,
  PIO2_2 = 6.0771005063039659766e-11,
  PIO2_2T = 2.02226624879595063154e-21,
  PIO2_3 = 2.0222662487111664558e-21,
  PIO2_3T = 8.47842766036889956997e-32,
  PIO4 = 0.7853981633974483;
// x as n quarter turns and a remainder y0 + y1 in [-pi/4, pi/4], for |x| up to 2^20 pi/2. Larger angles throw: the
// bake has none, and the full reduction is not worth porting for them.
function reduce(x: number): [n: number, y0: number, y1: number] {
  if (!(Math.abs(x) < 1647099.3291652855)) throw new RangeError(`No portable sin or cos of ${x}`);
  let fn = x * INV_PIO2 + TO_INT - TO_INT;
  let r = x - fn * PIO2_1,
    w = fn * PIO2_1T;
  // The quotient can be off by one where x is near a multiple of pi/4 and the reduction rounds the other way.
  if (r - w < -PIO4) {
    fn--;
    r = x - fn * PIO2_1;
    w = fn * PIO2_1T;
  } else if (r - w > PIO4) {
    fn++;
    r = x - fn * PIO2_1;
    w = fn * PIO2_1T;
  }
  let y0 = r - w;
  const ex = (high(x) >> 20) & 0x7ff;
  if (ex - ((high(y0) >> 20) & 0x7ff) > 16) {
    // Cancellation: a second, and then a third, part of pi/2.
    let t = r;
    w = fn * PIO2_2;
    r = t - w;
    w = fn * PIO2_2T - (t - r - w);
    y0 = r - w;
    if (ex - ((high(y0) >> 20) & 0x7ff) > 49) {
      t = r;
      w = fn * PIO2_3;
      r = t - w;
      w = fn * PIO2_3T - (t - r - w);
      y0 = r - w;
    }
  }
  return [fn & 3, y0, r - y0 - w];
}
function sin(x: number): number {
  if (Math.abs(x) <= PIO4) return Math.abs(x) < 7.450580596923828e-9 ? x : kernelSin(x, 0, 0);
  if (!Number.isFinite(x)) return NaN;
  const [n, y0, y1] = reduce(x);
  if (n === 0) return kernelSin(y0, y1, 1);
  if (n === 1) return kernelCos(y0, y1);
  if (n === 2) return -kernelSin(y0, y1, 1);
  return -kernelCos(y0, y1);
}
function cos(x: number): number {
  if (Math.abs(x) <= PIO4) return Math.abs(x) < 7.450580596923828e-9 ? 1 : kernelCos(x, 0);
  if (!Number.isFinite(x)) return NaN;
  const [n, y0, y1] = reduce(x);
  if (n === 0) return kernelCos(y0, y1);
  if (n === 1) return -kernelSin(y0, y1, 1);
  if (n === 2) return -kernelCos(y0, y1);
  return kernelSin(y0, y1, 1);
}

// ---- atan and atan2: msun's s_atan.c and e_atan2.c, for finite arguments
const ATAN_HI = [
  4.63647609000806093515e-1, 7.85398163397448278999e-1, 9.82793723247329054082e-1,
  1.570796326794896558,
] as const;
const ATAN_LO = [
  2.26987774529616870924e-17, 3.06161699786838301793e-17, 1.39033110312309984516e-17,
  6.12323399573676603587e-17,
] as const;
const AT = [
  3.33333333333329318027e-1, -1.99999999998764832476e-1, 1.42857142725034663711e-1,
  -1.1111110405462355788e-1, 9.09088713343650656196e-2, -7.69187620504482999495e-2,
  6.66107313738753120669e-2, -5.83357013379057348645e-2, 4.97687799461593236017e-2,
  -3.6531572744216915527e-2, 1.62858201153657823623e-2,
] as const;
function atan(v: number): number {
  let x = Math.abs(v),
    id: -1 | 0 | 1 | 2 | 3;
  if (!(x < 73786976294838206464)) return x === x ? Math.sign(v) * (ATAN_HI[3] + ATAN_LO[3]) : NaN;
  if (x < 0.4375) {
    if (x < 7.450580596923828e-9) return v;
    id = -1;
    x = v;
  } else if (x < 1.1875) {
    if (x < 0.6875) [id, x] = [0, (2 * x - 1) / (2 + x)];
    else [id, x] = [1, (x - 1) / (x + 1)];
  } else if (x < 2.4375) [id, x] = [2, (x - 1.5) / (1 + 1.5 * x)];
  else [id, x] = [3, -1 / x];
  const z = x * x,
    w = z * z;
  const s1 = z * (AT[0] + w * (AT[2] + w * (AT[4] + w * (AT[6] + w * (AT[8] + w * AT[10])))));
  const s2 = w * (AT[1] + w * (AT[3] + w * (AT[5] + w * (AT[7] + w * AT[9]))));
  if (id === -1) return x - x * (s1 + s2);
  const r = ATAN_HI[id] - (x * (s1 + s2) - ATAN_LO[id] - x);
  return v < 0 ? -r : r;
}
const PI = 3.141592653589793116,
  PI_LO = 1.2246467991473532e-16,
  PIO2 = 1.570796326794896558;
function atan2(y: number, x: number): number {
  if (!Number.isFinite(x) || !Number.isFinite(y)) return NATIVE.atan2(y, x);
  if (x === 1) return atan(y);
  const m = (x < 0 || Object.is(x, -0) ? 2 : 0) + (y < 0 || Object.is(y, -0) ? 1 : 0);
  if (y === 0) return m === 2 ? PI : m === 3 ? -PI : y;
  if (x === 0) return y < 0 ? -PIO2 : PIO2;
  const k = ((high(y) >> 20) & 0x7ff) - ((high(x) >> 20) & 0x7ff);
  let z: number;
  if (k > 60) z = PIO2 + 0.5 * PI_LO;
  else if (x < 0 && k < -60) z = 0;
  else z = atan(Math.abs(y / x));
  if (m === 0) return z;
  if (m === 1) return -z;
  if (m === 2) return PI - (z - PI_LO);
  return z - PI_LO - PI;
}

// ---- exp and log: msun's e_exp.c and e_log.c
const LN2_HI = 6.9314718036912381649e-1,
  LN2_LO = 1.90821492927058770002e-10,
  INV_LN2 = 1.442695040888963387,
  P1 = 1.66666666666666019037e-1,
  P2 = -2.77777777770155933842e-3,
  P3 = 6.61375632143793436117e-5,
  P4 = -1.6533902205465251539e-6,
  P5 = 4.13813679705723846039e-8;
function exp(x: number): number {
  if (x !== x) return NaN;
  if (x > 709.782712893383973096) return Infinity;
  if (x < -745.13321910194110842) return 0;
  const ax = Math.abs(x);
  let hi = x,
    lo = 0,
    k = 0;
  // |x| over half of ln 2: x as k ln 2 + hi - lo, with |hi - lo| at most half of ln 2.
  if (ax > 0.34657359027997264) {
    if (ax < 1.0397207708399179) k = x < 0 ? -1 : 1;
    else k = Math.trunc(INV_LN2 * x + (x < 0 ? -0.5 : 0.5));
    hi = x - k * LN2_HI;
    lo = k * LN2_LO;
    x = hi - lo;
  } else if (ax < 3.725290298461914e-9) return 1 + x;
  const xx = x * x,
    c = x - xx * (P1 + xx * (P2 + xx * (P3 + xx * (P4 + xx * P5))));
  const y = 1 + ((x * c) / (2 - c) - lo + hi);
  return k === 0 ? y : scale(y, k);
}
const LG1 = 6.66666666666673513e-1,
  LG2 = 3.999999999940941908e-1,
  LG3 = 2.857142874366239149e-1,
  LG4 = 2.222219843214978396e-1,
  LG5 = 1.818357216161805012e-1,
  LG6 = 1.531383769920937332e-1,
  LG7 = 1.479819860511658591e-1;
function log(x: number): number {
  if (!(x > 0) || x === Infinity) return x === 0 ? -Infinity : x === Infinity ? x : NaN;
  let k = 0;
  if (x < 2.2250738585072014e-308) {
    x *= 18014398509481984;
    k -= 54;
  }
  let hx = high(x) + 0x3ff00000 - 0x3fe6a09e;
  k += (hx >> 20) - 0x3ff;
  hx = (hx & 0x000fffff) + 0x3fe6a09e;
  x = withHigh(x, hx);
  const f = x - 1,
    hfsq = 0.5 * f * f,
    s = f / (2 + f),
    z = s * s,
    w = z * z;
  const r = z * (LG1 + w * (LG3 + w * (LG5 + w * LG7))) + w * (LG2 + w * (LG4 + w * LG6));
  return s * (hfsq + r) + k * LN2_LO - hfsq + f + k * LN2_HI;
}

// ---- the rest
// x to a whole power by squaring, or by way of log and exp: within a few ulps, which is all the bake needs.
function pow(x: number, y: number): number {
  if (Number.isInteger(y) && Math.abs(y) <= 64) {
    let r = 1,
      b = x,
      n = Math.abs(y);
    for (; n > 0; n >>= 1, b *= b) if (n & 1) r *= b;
    return y < 0 ? 1 / r : r;
  }
  if (x > 0 && Number.isFinite(x) && Number.isFinite(y)) return exp(y * log(x));
  return NATIVE.pow(x, y);
}
const LN10 = 2.302585092994046;
// Exact for the powers of ten that a double holds exactly, as three.js's mergeVertices needs.
function log10(x: number): number {
  const r = log(x) / LN10,
    n = Math.round(r);
  return n >= 0 && n <= 22 && pow(10, n) === x ? n : r;
}
function hypot(...v: number[]): number {
  let s = 0;
  for (const x of v) s += x * x;
  return Math.sqrt(s);
}

export const PORTABLE = { sin, cos, atan2, exp, log, pow, log10, hypot };
// Math's other inexact functions, which the bake does not use. withPortableMath makes them throw, so that a use added
// later fails the build instead of making it differ between machines.
const UNPORTED = [
  'acos',
  'acosh',
  'asin',
  'asinh',
  'atan',
  'atanh',
  'cbrt',
  'cosh',
  'expm1',
  'log1p',
  'log2',
  'sinh',
  'tan',
  'tanh',
] as const;
type MathFunction = keyof typeof PORTABLE | (typeof UNPORTED)[number];

/** Runs fn with Math's inexact functions replaced by the portable ones above, and returns what it returns. */
export function withPortableMath<T>(fn: () => T): T {
  const math: Record<MathFunction, (...args: number[]) => number> = Math;
  // Object.keys gives string[]; PORTABLE's keys are exactly its own.
  const ported = Object.keys(PORTABLE) as (keyof typeof PORTABLE)[];
  const saved = new Map([...ported, ...UNPORTED].map((name) => [name, math[name]]));
  Object.assign(Math, PORTABLE);
  for (const name of UNPORTED)
    math[name] = () => {
      throw new Error(`Math.${name} has no portable version (board/build/portable-math.ts)`);
    };
  try {
    return fn();
  } finally {
    for (const [name, f] of saved) math[name] = f;
  }
}
