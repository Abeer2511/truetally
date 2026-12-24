import { cn } from "@/lib/utils";

const TAU = Math.PI * 2;

function polarPath(radiusAt: (angle: number) => number, steps: number): string {
  let d = "";
  for (let i = 0; i <= steps; i += 1) {
    const angle = (i / steps) * TAU;
    const radius = radiusAt(angle);
    const x = (radius * Math.cos(angle)).toFixed(2);
    const y = (radius * Math.sin(angle)).toFixed(2);
    d += `${i === 0 ? "M" : "L"}${x} ${y} `;
  }
  return `${d}Z`;
}

function buildRosette(outerLayers: number, innerLayers: number, steps: number): string[] {
  const paths: string[] = [];
  for (let layer = 0; layer < outerLayers; layer += 1) {
    const phase = (layer / outerLayers) * (TAU / 12);
    paths.push(
      polarPath(
        (t) => 78 + 16 * Math.cos(12 * t + 12 * phase) + 7 * Math.cos(5 * t - 5 * phase),
        steps,
      ),
    );
  }
  for (let layer = 0; layer < innerLayers; layer += 1) {
    const phase = (layer / innerLayers) * (TAU / 8);
    paths.push(polarPath((t) => 40 + 9 * Math.cos(8 * t + 8 * phase), Math.round(steps / 2)));
  }
  return paths;
}

function buildBand(lines: number): string[] {
  const paths: string[] = [];
  for (let line = 0; line < lines; line += 1) {
    let d = "";
    for (let x = 0; x <= 600; x += 2) {
      const envelope = 0.65 + 0.35 * Math.sin((TAU * x) / 300);
      const y = 30 + 16 * envelope * Math.sin((TAU * x) / 96 + (line * Math.PI) / 12);
      d += `${x === 0 ? "M" : "L"}${x} ${y.toFixed(2)} `;
    }
    paths.push(d.trim());
  }
  return paths;
}

const ROSETTE_PATHS = buildRosette(16, 10, 360);
const MARK_PATHS = buildRosette(6, 0, 240);
const BAND_PATHS = buildBand(12);

export type GuillocheVariant = "rosette" | "mark" | "band";

const VARIANTS: Record<
  GuillocheVariant,
  { viewBox: string; paths: string[]; preserveAspectRatio?: string }
> = {
  rosette: { viewBox: "-120 -120 240 240", paths: ROSETTE_PATHS },
  mark: { viewBox: "-104 -104 208 208", paths: MARK_PATHS },
  band: { viewBox: "0 0 600 60", paths: BAND_PATHS, preserveAspectRatio: "none" },
};

interface GuillocheProps {
  variant: GuillocheVariant;
  className?: string;
}

/** Banknote-style guilloche line art. Decorative only; colour comes from `currentColor`. */
export function Guilloche({ variant, className }: GuillocheProps) {
  const spec = VARIANTS[variant];
  return (
    <svg
      viewBox={spec.viewBox}
      preserveAspectRatio={spec.preserveAspectRatio}
      fill="none"
      stroke="currentColor"
      strokeWidth={1}
      aria-hidden="true"
      focusable="false"
      className={cn("pointer-events-none", className)}
    >
      {spec.paths.map((d, index) => (
        <path key={index} d={d} vectorEffect="non-scaling-stroke" />
      ))}
    </svg>
  );
}
