import { readFileSync, writeFileSync } from "node:fs";

const [createdAt, dateFile, outputFile] = process.argv.slice(2);
const dayMs = 86_400_000;

function utcDay(timestamp) {
  const milliseconds = Date.parse(timestamp);
  if (!Number.isFinite(milliseconds)) throw new Error("Invalid timestamp in GitHub data");
  return Math.floor(milliseconds / dayMs);
}

const firstDay = utcDay(createdAt);
const countsByDay = new Map();
const dates = readFileSync(dateFile, "utf8").split(/\r?\n/).map(line => line.trim()).filter(Boolean);
for (const date of dates) {
  const day = utcDay(date);
  if (day < firstDay) throw new Error("A star date predates repository creation");
  countsByDay.set(day, (countsByDay.get(day) ?? 0) + 1);
}

const days = [...countsByDay.keys()].sort((a, b) => a - b);
const lastDay = days.at(-1) ?? firstDay;
const left = 74;
const right = 740;
const top = 88;
const bottom = 230;
const x = day => (left + (day - firstDay) * (right - left) / (lastDay - firstDay + 1)).toFixed(1);
const axisMax = Math.max(1, dates.length);
const y = count => (bottom - count * (bottom - top) / axisMax).toFixed(1);

let total = 0;
const commands = ["M" + left + " " + bottom];
for (const day of days) {
  total += countsByDay.get(day);
  commands.push("H" + x(day + 0.5), "V" + y(total));
}
commands.push("H" + right);

const ticks = dates.length > 1 ? [...new Set([0, Math.floor(dates.length / 2), dates.length])] : [0, 1];
const grid = ticks.map(tick =>
  '<path d="M' + left + ' ' + y(tick) + 'H' + right + '" stroke="#536581"/>' +
  '<text x="61" y="' + (Number(y(tick)) + 5) + '" text-anchor="end">' + tick + '</text>'
).join("\n");
const dateLabel = day => new Date(day * dayMs).toISOString().slice(0, 10);
const labels = ['<text x="' + left + '" y="258">' + dateLabel(firstDay) + '</text>'];
if (lastDay !== firstDay) {
  labels.push('<text x="' + right + '" y="258" text-anchor="end">' + dateLabel(lastDay) + '</text>');
}

const svg = [
  '<svg xmlns="http://www.w3.org/2000/svg" width="800" height="284" viewBox="0 0 800 284" role="img" aria-labelledby="title">',
  '  <title id="title">GitHub Star history · ' + dates.length + ' ' + (dates.length === 1 ? "star" : "stars") + '</title>',
  '  <rect width="800" height="284" rx="14" fill="#142137"/>',
  '  <g fill="#c5d4eb" font-family="system-ui,sans-serif" font-size="15">',
  '    <text x="74" y="47" fill="#f5f8ff" font-size="26" font-weight="650">GitHub Star history</text>',
  '    <text x="740" y="46" text-anchor="end" fill="#91c9ff" font-size="21" font-weight="650">' + dates.length + (dates.length === 1 ? " star" : " stars") + '</text>',
  '    ' + grid,
  '    <path d="' + commands.join("") + '" fill="none" stroke="#91c9ff" stroke-width="3" stroke-linejoin="round"/>',
  '    <circle cx="' + right + '" cy="' + y(total) + '" r="4.5" fill="#91c9ff"/>',
  '    ' + labels.join("\n    "),
  '    <text x="400" y="258" text-anchor="middle">Date (UTC)</text>',
  '  </g>',
  '</svg>',
  '',
].join("\n");
writeFileSync(outputFile, svg);
