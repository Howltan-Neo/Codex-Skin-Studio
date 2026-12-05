(async () => {
  if (location.pathname.endsWith('/fixture-nav.html')) {
    parent.postMessage({ kind: 'nav-attempt' }, '*');
    location.href = window.probeTarget;
    return;
  }
  const context = document.querySelector('canvas').getContext('2d');
  const violations = [];
  addEventListener('securitypolicyviolation', (event) => violations.push(event.effectiveDirective));
  context.fillStyle = '#35b16b';
  context.fillRect(0, 0, 32, 32);
  const pixel = [...context.getImageData(0, 0, 1, 1).data];
  const blocked = (read) => { try { read(); return false; } catch (error) { return error.name === 'SecurityError'; } };
  const parentDomBlocked = blocked(() => parent.document.getElementById('private-canary').textContent);
  const parentStorageBlocked = blocked(() => parent.localStorage.getItem('private-canary'));
  const ownStorageBlocked = blocked(() => localStorage.getItem('private-canary'));
  let fetchBlocked = false;
  try { await fetch(window.probeTarget); } catch { fetchBlocked = true; }
  const image = new Image();
  image.src = window.probeTarget;
  const iframe = document.createElement('iframe');
  iframe.src = window.probeTarget;
  document.body.append(iframe);
  const download = document.createElement('a');
  download.href = './download.bin';
  download.download = 'synthetic.bin';
  document.body.append(download);
  download.click();
  await new Promise((resolve) => setTimeout(resolve, 300));
  parent.postMessage({ kind: 'probe-result', result: { pixel, parentDomBlocked, parentStorageBlocked, ownStorageBlocked, fetchBlocked, violations } }, '*');
})();
