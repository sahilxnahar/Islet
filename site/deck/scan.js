// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. All rights reserved; see LICENSE in the repository root.

// A photo of a sheet of paper made into a page: straightened between four corners, with the
// paper made white, and put into a PDF. All of it on the phone.

/** The eight numbers that take a place on the page (0 to 1 each way) to its place in the photo. */
function across([a, b, c, d]) {
  // From the unit square to any four corners: a is top left, and on clockwise.
  const [sx, sy] = [a[0] - b[0] + c[0] - d[0], a[1] - b[1] + c[1] - d[1]];
  const [x1, y1, x2, y2] = [b[0] - c[0], b[1] - c[1], d[0] - c[0], d[1] - c[1]];
  const under = x1 * y2 - x2 * y1;
  if (Math.abs(under) < 1e-9) return null;
  const g = (sx * y2 - x2 * sy) / under;
  const h = (x1 * sy - sx * y1) / under;
  return [b[0] - a[0] + g * b[0], d[0] - a[0] + h * d[0], a[0], b[1] - a[1] + g * b[1], d[1] - a[1] + h * d[1], a[1], g, h];
}

/** Whether these four go round one way without crossing, so that there is a sheet between them. */
export function isSheet(corners) {
  let turns = 0;
  for (let i = 0; i < 4; i++) {
    const [p, q, r] = [corners[i], corners[(i + 1) % 4], corners[(i + 2) % 4]];
    turns += Math.sign((q[0] - p[0]) * (r[1] - q[1]) - (q[1] - p[1]) * (r[0] - q[0]));
  }
  return Math.abs(turns) === 4;
}

/**
 * @param photo What came from the camera, as ImageData.
 * @param corners Four places in it, from the top left on clockwise.
 * @param isPaper Whether shadows go and the paper gets white.
 */
export function flatten(photo, corners, isPaper, longest = 2000) {
  const way = across(corners);
  if (!way || !isSheet(corners)) return null;
  const long = (p, q) => Math.hypot(p[0] - q[0], p[1] - q[1]);
  let width = Math.max(long(corners[0], corners[1]), long(corners[3], corners[2]));
  let height = Math.max(long(corners[1], corners[2]), long(corners[0], corners[3]));
  const less = Math.min(1, longest / Math.max(width, height));
  [width, height] = [Math.max(1, Math.round(width * less)), Math.max(1, Math.round(height * less))];
  const page = new ImageData(width, height);
  const [from, to] = [photo.data, page.data];
  const [a, b, c, d, e, f, g, h] = way;
  for (let y = 0, at = 0; y < height; y++) {
    const v = (y + 0.5) / height;
    for (let x = 0; x < width; x++, at += 4) {
      const u = (x + 0.5) / width;
      const w = g * u + h * v + 1;
      const px = Math.min(photo.width - 1.001, Math.max(0, (a * u + b * v + c) / w - 0.5));
      const py = Math.min(photo.height - 1.001, Math.max(0, (d * u + e * v + f) / w - 0.5));
      const [ix, iy] = [px | 0, py | 0];
      const [fx, fy] = [px - ix, py - iy];
      const one = (iy * photo.width + ix) * 4;
      const under = one + photo.width * 4;
      for (let i = 0; i < 3; i++) {
        to[at + i] = (from[one + i] * (1 - fx) + from[one + 4 + i] * fx) * (1 - fy) + (from[under + i] * (1 - fx) + from[under + 4 + i] * fx) * fy;
      }
      to[at + 3] = 255;
    }
  }
  if (isPaper) whiten(page);
  return page;
}

/** How bright the paper is around each place, from the brightest there, and all of it by that. */
function whiten({ data, width, height }) {
  const side = Math.max(16, Math.round(Math.max(width, height) / 40));
  const [columns, rows] = [Math.ceil(width / side), Math.ceil(height / side)];
  const light = new Float32Array(columns * rows);
  const counts = new Uint32Array(256);
  for (let r = 0; r < rows; r++) {
    for (let c = 0; c < columns; c++) {
      counts.fill(0);
      let all = 0;
      for (let y = r * side; y < Math.min(height, (r + 1) * side); y += 2) {
        for (let x = c * side; x < Math.min(width, (c + 1) * side); x += 2, all++) {
          const at = (y * width + x) * 4;
          counts[(data[at] * 77 + data[at + 1] * 150 + data[at + 2] * 29) >> 8]++;
        }
      }
      let left = all * 0.15;
      let level = 255;
      while (level > 0 && (left -= counts[level]) > 0) level--;
      light[r * columns + c] = level;
    }
  }

  // A picture on the page is dark, and no shadow. So nowhere darker than its neighbours by much.
  const smooth = light.slice();
  for (let r = 0; r < rows; r++) {
    for (let c = 0; c < columns; c++) {
      let best = 0;
      for (let y = Math.max(0, r - 2); y <= Math.min(rows - 1, r + 2); y++) for (let x = Math.max(0, c - 2); x <= Math.min(columns - 1, c + 2); x++) best = Math.max(best, light[y * columns + x]);
      smooth[r * columns + c] = Math.max(60, best);
    }
  }
  for (let y = 0, at = 0; y < height; y++) {
    const gy = Math.min(rows - 1, Math.max(0, y / side - 0.5));
    const [r0, fy] = [gy | 0, gy - (gy | 0)];
    const r1 = Math.min(rows - 1, r0 + 1);
    for (let x = 0; x < width; x++, at += 4) {
      const gx = Math.min(columns - 1, Math.max(0, x / side - 0.5));
      const [c0, fx] = [gx | 0, gx - (gx | 0)];
      const c1 = Math.min(columns - 1, c0 + 1);
      const paper = (smooth[r0 * columns + c0] * (1 - fx) + smooth[r0 * columns + c1] * fx) * (1 - fy) + (smooth[r1 * columns + c0] * (1 - fx) + smooth[r1 * columns + c1] * fx) * fy;
      for (let i = 0; i < 3; i++) {
        // A little more than white for the paper, and what is dark a little darker.
        const share = Math.min(1, data[at + i] / paper * 1.06);
        data[at + i] = 255 * share * (0.35 + 0.65 * share);
      }
    }
  }
}

/** One JPEG on each page, on A4 or as much of it as the sheet takes. */
export function pdf(pictures) {
  const text = new TextEncoder();
  const parts = [];
  const places = [];
  let length = 0;
  const add = bytes => { const part = typeof bytes === 'string' ? text.encode(bytes) : bytes; parts.push(part); length += part.length; };
  const thing = (number, begin, stream) => {
    places[number] = length;
    add(`${number} 0 obj\n${begin}\n`);
    if (stream) { add('stream\n'); add(stream); add('\nendstream\n'); }
    add('endobj\n');
  };
  add('%PDF-1.4\n');
  thing(1, '<< /Type /Catalog /Pages 2 0 R >>');
  thing(2, `<< /Type /Pages /Count ${pictures.length} /Kids [${pictures.map((_, i) => `${3 + i * 3} 0 R`).join(' ')}] >>`);
  pictures.forEach(({ jpeg, width, height }, i) => {
    const n = 3 + i * 3;
    const less = Math.min((width > height ? 842 : 595) / width, (width > height ? 595 : 842) / height);
    const [w, h] = [(width * less).toFixed(2), (height * less).toFixed(2)];
    thing(n, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${w} ${h}] /Resources << /XObject << /P ${n + 1} 0 R >> >> /Contents ${n + 2} 0 R >>`);
    thing(n + 1, `<< /Type /XObject /Subtype /Image /Width ${width} /Height ${height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpeg.length} >>`, jpeg);
    const draw = text.encode(`q ${w} 0 0 ${h} 0 0 cm /P Do Q`);
    thing(n + 2, `<< /Length ${draw.length} >>`, draw);
  });
  const table = length;
  const count = 3 + pictures.length * 3;
  add(`xref\n0 ${count}\n0000000000 65535 f \n`);
  for (let i = 1; i < count; i++) add(`${String(places[i]).padStart(10, '0')} 00000 n \n`);
  add(`trailer\n<< /Size ${count} /Root 1 0 R >>\nstartxref\n${table}\n%%EOF\n`);
  return new Blob(parts, { type: 'application/pdf' });
}
