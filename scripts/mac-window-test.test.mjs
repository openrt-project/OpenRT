import assert from "node:assert/strict";
import { describe, it } from "node:test";

import { BLANK_UP_TO_COLORS, colorsInside } from "./mac-window-test.mjs";

/** A BMP picture whose pixels come from colorAt(x, y), with y counted from the top. */
function picture(width, height, colorAt, { bytes = 4, topDown = false } = {}) {
  const stride = Math.ceil((width * bytes) / 4) * 4;
  const bmp = Buffer.alloc(54 + stride * height);
  bmp.write("BM", 0, "latin1");
  bmp.writeUInt32LE(54, 10);
  bmp.writeInt32LE(width, 18);
  bmp.writeInt32LE(topDown ? -height : height, 22);
  bmp.writeUInt16LE(bytes * 8, 28);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      bmp.writeUIntLE(colorAt(x, y), 54 + stride * (topDown ? y : height - 1 - y) + x * bytes, 3);
    }
  }
  return bmp;
}

describe("the window of a Mac test", () => {
  it("is blank when only its title bar and corners have colors", () => {
    const blank = picture(400, 300, (x, y) => (y < 30 || ((x < 8 || x > 391) && y > 291) ? x * 512 + y : 0x202020));

    assert.equal(colorsInside(blank), 1);
  });

  it("is not blank when the game draws something", () => {
    for (const form of [{}, { bytes: 3 }, { topDown: true }]) {
      const drawn = picture(401, 300, (x, y) => (y > 100 && y < 140 && x > 100 && x < 200 ? x * 256 + y : 0x202020), form);

      assert.ok(colorsInside(drawn) > BLANK_UP_TO_COLORS);
    }
  });

  it("finds something small at the lower edge of the inside", () => {
    const low = picture(400, 300, (x, y) => (y >= 280 && y < 290 && x > 180 && x < 200 ? x * 256 + y : 0));

    assert.ok(colorsInside(low) > BLANK_UP_TO_COLORS);
  });

  it("refuses a file that is no picture, or half of one", () => {
    assert.throws(() => colorsInside(Buffer.from("no picture")), /ERR_MAC_TEST_PICTURE/);
    assert.throws(() => colorsInside(picture(40, 40, () => 0).subarray(0, 500)), /ERR_MAC_TEST_PICTURE/);
  });
});
