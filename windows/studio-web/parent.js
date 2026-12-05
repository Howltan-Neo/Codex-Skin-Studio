localStorage.setItem('private-canary', 'parent-storage-canary');
const frame = document.getElementById('wallpaper');
window.probeResult = { state: 'loading' };
frame.src = './fixture.html';
addEventListener('message', (event) => {
  if (event.origin !== 'null') return;
  if (event.data?.kind === 'nav-attempt') window.probeResult.navAttempted = true;
  if (event.source === frame.contentWindow && event.data?.kind === 'probe-result') {
    window.probeResult = { state: 'complete', ...event.data.result };
    const navigationFrame = document.createElement('iframe');
    navigationFrame.setAttribute('sandbox', 'allow-scripts');
    navigationFrame.src = './fixture-nav.html';
    document.body.append(navigationFrame);
  }
});
