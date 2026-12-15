import test from 'node:test';
import assert from 'node:assert/strict';
import { adaptMediaWidgets } from './scene-audio-templates.mjs';

test('hides playback-controlled media and thumbnail layers without executing scripts', () => {
  const metadata = { objects: [
    { id: 1, visible: { value: true, script: 'export function mediaPlaybackChanged(event) { thisLayer.visible = true; }' } },
    { id: 2, instance: { usertextures: [{ type: 'system', name: '$mediaThumbnail' }] } },
    { id: 3, text: { value: 'Title', script: 'export function mediaPropertiesChanged(event) {}' } },
    { id: 4, visible: { user: 'show_musicbar', value: true }, image: 'models/util/solidlayer.json' },
    { id: 5, text: { value: 'Clock', script: 'export function update(value) { return value; }' } },
  ] };
  assert.equal(adaptMediaWidgets(metadata), true);
  assert.deepEqual(metadata.objects.slice(0, 3).map(o => o.visible), [false, false, false]);
  assert.notEqual(metadata.objects[3].visible, false);
  assert.equal(metadata.objects[4].visible, undefined);
  assert.equal(adaptMediaWidgets(metadata), false);
});

test('requires both media cover and text before hiding a player root', () => {
  const cover = { id: 2, parent: 1, instance: { usertextures: [{ type: 'system', name: '$mediaThumbnail' }] } };
  const text = { id: 3, parent: 1, text: { script: 'export function mediaPropertiesChanged(event) {}' } };
  const root = { id: 1, name: 'Player_Root' };
  adaptMediaWidgets({ objects: [root, cover, text] });
  assert.equal(root.visible, false);
  const incomplete = { id: 4, name: 'Player_Root' };
  adaptMediaWidgets({ objects: [incomplete, { ...cover, parent: 4 }] });
  assert.equal(incomplete.visible, undefined);
});

test('recognizes a shared playback controller without hiding other shared scripts', () => {
  const controller = { visible: { script: 'return shared.st.phase;' }, alpha: { script: 'function mediaPlaybackChanged(event) {}' } };
  const other = { visible: { script: 'return shared.st.phase;' }, alpha: { script: 'return 1;' } };
  adaptMediaWidgets({ objects: [controller, other] });
  assert.equal(controller.visible, false);
  assert.notEqual(other.visible, false);
});

test('hides media buttons and thumbnail effect layers only with both identifying signals', () => {
  const button = { visible: { script: "userVal('smtcbtn', false); shared.btn.token++;" } };
  const normalButton = { visible: { script: 'shared.btn.token++;' } };
  const pass = { usertextures: [{ type: 'system', name: '$mediaThumbnail' }], constantshadervalues: { opacity: { script: 'function mediaThumbnailChanged(event) { thisLayer.visible = true; }' } } };
  const effect = { effects: [{ passes: [pass] }] };
  const artwork = { effects: [{ passes: [{ usertextures: pass.usertextures }] }] };
  const unrelated = { effects: [{ passes: [{ constantshadervalues: pass.constantshadervalues }] }] };
  adaptMediaWidgets({ objects: [button, normalButton, effect, artwork, unrelated] });
  assert.equal(button.visible, false);
  assert.equal(effect.visible, false);
  assert.notEqual(normalButton.visible, false);
  assert.equal(artwork.visible, undefined);
  assert.equal(unrelated.visible, undefined);
});
