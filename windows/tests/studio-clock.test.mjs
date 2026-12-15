import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { runInNewContext } from "node:vm";

test("a Studio widget still is bounded, follows the next draw and excludes the current track", async () => {
  const source = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");
  const draws = [], posted = [];
  let paints = 0, size = 1024;
  const context = {
    window: { addEventListener() {} }, AbortController,
    requestAnimationFrame(done) { done(++paints); },
    document: {
      getElementById() { return { dataset: {} }; },
      createElement(name) {
        assert.equal(name, "canvas");
        return {
          getContext() {
            // No text/track drawing methods. The artist and title must not
            // reach a still, even if the live overlay is currently visible.
            return { drawImage(canvas, x, y, width, height) { draws.push([canvas.id, x, y, width, height]); } };
          },
          toBlob(callback) { callback({ size }); },
        };
      },
    },
    fetch(url, { body }) { posted.push([url, body.size]); return Promise.resolve({ ok: true }); },
  };
  runInNewContext(source, context);
  runInNewContext("track = 'Transient title'; showTrack = true", context);
  await context.sendWidgetStill({ width: 2560, height: 1440, id: 5 }, 41);
  assert.deepEqual(draws, [[5, 0, 0, 1280, 720]]);
  assert.equal(paints, 2);
  size = 1_500_001;
  await context.sendWidgetStill({ width: 1080, height: 1920, id: 6 }, 42);
  assert.deepEqual(draws.at(-1), [6, 0, 0, 540, 960]);
  assert.deepEqual(posted, [["./still/41", 1024]]);
});

test("wallpaper clock updates through midnight without evaluating author code", async () => {
  const source = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");
  let timestamp = new Date(2026, 11, 3, 23, 59, 59).getTime();
  class TestDate extends Date { static now() { return timestamp; } }
  const environment = { Date: TestDate, AbortController, window: { addEventListener() {} },
    document: { getElementById() { return { dataset: { width: "2", height: "2" } }; } } };
  runInNewContext(source, environment);
  const readClock = environment.createStudioClock(
    "throw new Error('This should never run'); new Date(); clock.getHours(); clock.getMinutes();",
    { text: "00:21", textScriptProps: { use24hFormat: true, showSeconds: true } });
  const readDate = environment.createStudioClock(
    "new Date(); now.getFullYear(); now.getMonth(); now.getDate(); now.getDay();", {});
  assert.equal(readClock.init(), "23:59:59");
  assert.equal(readDate.init(), "2026-12-03 THU");
  timestamp += 1000;
  assert.equal(readClock.callUpdate(), "00:00:00");
  assert.equal(readDate.callUpdate(), "2026-12-04 FRI");
  assert.equal(environment.createStudioClock("new Date(); performance.now()", {}), null);
});

test("split clock digits, calendar and localized labels follow the local day", async () => {
  const source = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");
  let timestamp = new Date(2026, 11, 31, 23, 59, 59).getTime();
  class LocalDate extends Date { static now() { return timestamp; } }
  const env = { Date: LocalDate, AbortController, window: { addEventListener() {} },
    document: { getElementById() { return { dataset: {} }; } } };
  runInNewContext(source, env);
  const fields = ["hours0", "hours1", "minutes0", "minutes1", "year", "monthDay", "weekday"];
  const parts = fields.map(part => env.createStudioClock("studio-clock:24:" + part, {}));
  const twelve = fields.slice(0, 2).map(part => env.createStudioClock("studio-clock:12:" + part, {}));
  const format = (methods, text) => env.createStudioClock("const d = new Date();" +
    methods.map(name => "d.get" + name + "();").join(""), { text });
  const ampm = format(["Hours", "Minutes"], "AM");
  const english = format(["Day"], "Wednesday");
  const spaced = format(["Date", "Day"], "W E D N E S D A Y");
  const date = format(["Date", "Month", "Day"], "5月20日 周三");
  const short = format(["Date", "Month"], "28 May");
  const full = format(["Hours", "Minutes", "Date", "Month", "FullYear"], "2024 年 03月 25 日");
  assert.deepEqual(parts.map(part => part.init()), ["2", "3", "5", "9", "2026年", "12月31日", "四"]);
  assert.equal(ampm.init(), "PM");
  timestamp += 1000;
  assert.deepEqual(parts.map(part => part.callUpdate()), ["0", "0", "0", "0", "2027年", "01月01日", "五"]);
  assert.equal(twelve.map(part => part.callUpdate()).join(""), "12");
  assert.deepEqual([ampm, english, spaced, date, short, full].map(p => p.callUpdate()),
    ["AM", "Friday", "F R I D A Y", "1月01日 周五", "1 Jan", "2027 年 01 月 01 日"]);
  timestamp = new Date(2026, 11, 15, 17, 34).getTime();
  assert.equal(twelve.map(part => part.callUpdate()).join(""), "05");
  assert.equal(parts.map(part => part.callUpdate()).join(""), "17342026年12月15日二");
  assert.equal(env.createStudioClock("studio-clock:24:hours2", {}), null);
  assert.equal(env.createStudioClock("shared.chTime_hours.charAt(1)", {}), null);
  assert.equal(format(["Day"], "unrelated"), null);
});

test("pattern dates, author punctuation, lunar years and vertical columns retain their own formats", async () => {
  const source = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");
  let now = new Date(2026, 11, 15, 17, 43, 52).getTime();
  class LocalDate extends Date { static now() { return now; } }
  const env = { Date: LocalDate, AbortController, window: { addEventListener() {} },
    document: { getElementById() { return { dataset: {} }; } } };
  runInNewContext(source, env);
  const all = "const d = new Date(); d.getDay();d.getMonth();d.getDate();d.getFullYear();d.getHours();d.getMinutes();";
  const date = env.createStudioClock(all + "scriptProperties.format", { textScriptProps: { format: "yyyy MM dd" } });
  assert.equal(date.init(), "2026 12 15");
  const day = env.createStudioClock("const date = new Date();date.getMonth();date.getDate();date.getFullYear();" +
    "day = ['SUN','MON','TUES','WED','THU','FRI','SAT'];return day[date.getDay()];", { textScriptProps: { monthFormat: "1", showDay: true } });
  const separate = env.createStudioClock("const date = new Date();date.getMonth();date.getDate();date.getFullYear();" +
    "dtt[0] + newLine", { textScriptProps: { monthFormat: "2", alignVertical: true } });
  assert.equal(day.init(), "TUES");
  assert.equal(separate.init(), "1\n5\n\nD\nE\nC\n\n2\n0\n2\n6");
  const jp = env.createStudioClock("shared.jpc_showWeek; '日曜日'; new Date();", {});
  assert.equal(jp.init(), "火曜日");
  const year = [1, 2, 3].map(n => env.createStudioClock("studio-calendar:ty" + n, {}));
  const time = [1, 2, 3, 4].map(n => env.createStudioClock("studio-calendar:th" + n, {}));
  const display = group => group.map(l => l.callUpdate()).join("");
  assert.equal(display(year), "丙午年");
  assert.equal(display(time), "酉初三刻");
  now = new Date(2027, 0, 1, 0, 0, 1).getTime();
  assert.equal(date.callUpdate(), "2027 01 01");
  assert.equal(display(year), "丙午年");
  assert.equal(display(time), "子正初刻");
  assert.equal(day.callUpdate(), "FRI");
  now = new Date(2028, 1, 29, 12, 1, 24).getTime();
  assert.equal(date.callUpdate(), "2028 02 29");
  assert.equal(display(year), "戊申年");
});
