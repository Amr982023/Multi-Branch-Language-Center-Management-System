import { useMemo } from "react";
import qrcode from "../lib/qrcode";

/**
 * A QR code drawn as a single SVG path.
 *
 * Vector, so it is sharp on paper at any size, and it needs no network - the old
 * card asked api.qrserver.com for an image, which printed blank on a machine with
 * no internet and was too coarse for a print shop.
 */
export default function QrCode({
  value,
  size,
  level = "Q",
  margin = 2,
  className = "",
  label = "QR code",
}) {
  const model = useMemo(() => {
    if (!value) return null;
    try {
      const qr = qrcode(0, level);
      qr.addData(value);
      qr.make();
      return qr;
    } catch {
      return null;
    }
  }, [value, level]);

  if (!model) {
    return (
      <div
        className={className}
        style={{ width: size || "100%", height: size || "100%" }}
      />
    );
  }

  const count = model.getModuleCount();
  const total = count + margin * 2;
  let path = "";
  for (let row = 0; row < count; row++) {
    for (let col = 0; col < count; col++) {
      if (model.isDark(row, col)) {
        path += `M${col + margin} ${row + margin}h1v1h-1z`;
      }
    }
  }

  return (
    <svg
      viewBox={`0 0 ${total} ${total}`}
      width={size || "100%"}
      height={size || "100%"}
      shapeRendering="crispEdges"
      className={className}
      role="img"
      aria-label={label}
    >
      <rect width={total} height={total} fill="#ffffff" />
      <path d={path} fill="#000000" />
    </svg>
  );
}
