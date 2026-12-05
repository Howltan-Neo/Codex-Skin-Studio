window.sceneProbe = { state: 'loading', diagnostics: [] };
const wallpaper = WebWallGL.createScene(document.getElementById('wallpaper'), {
  fps: 30,
  volume: 0,
  onDiagnostic(message, level) {
    if (window.sceneProbe.diagnostics.length < 12) {
      window.sceneProbe.diagnostics.push({ message: String(message).slice(0, 180), level });
    }
  },
});

async function capture() {
  const source = wallpaper.canvas || document.querySelector('canvas');
  if (!source || !source.width || !source.height) throw new Error('Canvas unavailable');
  const sample = document.createElement('canvas');
  sample.width = 160;
  sample.height = 90;
  const context = sample.getContext('2d', { willReadFrequently: true });
  context.drawImage(source, 0, 0, sample.width, sample.height);
  const bytes = context.getImageData(0, 0, sample.width, sample.height).data;
  let visiblePixels = 0;
  let nonBlackPixels = 0;
  for (let i = 0; i < bytes.length; i += 4) {
    if (bytes[i + 3] > 0) visiblePixels++;
    if (bytes[i] + bytes[i + 1] + bytes[i + 2] > 12) nonBlackPixels++;
  }
  return { png: sample.toDataURL('image/png'), width: source.width, height: source.height, visiblePixels, nonBlackPixels };
}

wallpaper.load(WebWallGL.httpSource('./scene')).then(async () => {
  await new Promise((resolve) => setTimeout(resolve, 1500));
  const first = await capture();
  await new Promise((resolve) => setTimeout(resolve, 2000));
  const second = await capture();
  window.sceneProbe = { state: 'complete', first, second, stats: wallpaper.stats, diagnostics: window.sceneProbe.diagnostics };
}).catch((error) => {
  window.sceneProbe = { state: 'failed', message: String(error), diagnostics: window.sceneProbe.diagnostics };
});
