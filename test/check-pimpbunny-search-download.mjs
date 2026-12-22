import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';

let definition;
const park = {
  register(value) { definition = value; },
  error(code, message, detail) { return Object.assign(new Error(message), {code, detail}); },
  url: {
    site(_source, value, base) {
      try {
        const url = new URL(String(value || ''), base);
        return url.hostname === 'pimpbunny.com' ? url : null;
      } catch { return null; }
    },
  },
};
const code = fs.readFileSync(new URL('../assets/sources/pimpbunny.js', import.meta.url), 'utf8');
vm.runInNewContext(code, {Park: park, URL}, {filename: 'pimpbunny.js'});
assert.ok(definition, 'PimpBunny should register a source');
assert.equal(definition.version, '0.0.5');
assert.equal(definition.searchFilters[0].default, 'site');

let requestedUrl = '';
const items = [
  {id: 'tag-match', title: 'A result whose tags match the query'},
  {id: 'title-match', title: 'Red heels in the title'},
];
definition.listing = async (url, _request, kind) => {
  requestedUrl = url;
  assert.equal(kind, 'search');
  return {items: [...items], page: 1, hasNext: false};
};
const siteSearch = await definition.search({keyword: 'heels'});
assert.match(requestedUrl, /\/zh\/search\/heels\//);
assert.deepEqual(siteSearch.items.map(item => item.id), ['tag-match', 'title-match'],
  'the global search should keep relevant results returned by the site');
const strictSearch = await definition.search({keyword: 'heels', filters: {match: 'all'}});
assert.deepEqual(strictSearch.items.map(item => item.id), ['title-match'],
  'explicit title and author matching should remain available');

const mediaUrl = 'https://pimpbunny.com/get_video/38/example/551000/551918/551918_720p.mp4/?token=demo';
const mediaUrls = {
  1440: 'https://pimpbunny.com/get_video/38/example/551000/551918/551918_1440p.mp4/?token=1440',
  1080: 'https://pimpbunny.com/get_video/38/example/551000/551918/551918_1080p.mp4/?token=1080',
  480: 'https://pimpbunny.com/get_video/38/example/551000/551918/551918.mp4/?token=480',
  360: 'https://pimpbunny.com/get_video/38/example/551000/551918/551918_360p.mp4/?token=360',
};
const props = JSON.stringify({
  videoId: [0, 551918],
  initialSource: [0, mediaUrl],
  sources: [1, [
    [0, {name: [0, '1440p'], quality: [0, '2k'], src: [0, mediaUrls[1440]]}],
    [0, {name: [0, '1080p'], quality: [0, 'hd'], src: [0, mediaUrls[1080]]}],
    [0, {name: [0, '720p'], quality: [0, null], src: [0, mediaUrl]}],
    [0, {name: [0, '480p'], quality: [0, null], src: [0, mediaUrls[480]]}],
    [0, {name: [0, '360p'], quality: [0, null], src: [0, mediaUrls[360]]}],
    [0, {name: [0, '1080p'], src: [0, 'https://cdn.invalid/video.mp4']}],
  ]],
});
definition.getPage = async () => ({
  doc: {
    querySelector() {
      return {
        getAttribute(name) { return name === 'src' ? 'blob:https://pimpbunny.com/player-session' : null; },
        querySelectorAll() { return []; },
      };
    },
    querySelectorAll(selector) {
      assert.equal(selector, '[props]');
      return [{getAttribute(name) { return name === 'props' ? props : null; }}];
    },
  },
  url: 'https://pimpbunny.com/zh/videos/example/',
});
const videos = await definition.videos('example');
assert.equal(videos.length, 5, 'all valid Astro video qualities should be available');
assert.deepEqual(Array.from(videos, line => line.quality), [1440, 1080, 720, 480, 360]);
const defaultLine = videos.find(line => line.url === mediaUrl);
assert.ok(defaultLine, 'the default signed address from Astro props should be preserved');
assert.equal(defaultLine.format, 'mp4');
assert.equal(defaultLine.quality, 720);
assert.equal(defaultLine.preferred, true, 'the site-selected default should remain recommended');
assert.ok(videos.some(line => line.url === mediaUrls[1440]), 'highest offered quality should be selectable');
assert.ok(videos.some(line => line.url === mediaUrls[480]), 'quality labels should be parsed when the URL has no suffix');
assert.ok(videos.every(line => !line.url.includes('cdn.invalid')), 'untrusted media hosts must be ignored');

const alternateOnlyProps = JSON.stringify({
  sources: [1, [[0, {name: [0, '720p'], src: [0, mediaUrl]}]]],
});
definition.getPage = async () => ({
  doc: {
    querySelector() { return null; },
    querySelectorAll(selector) {
      assert.equal(selector, '[props]');
      return [{getAttribute(name) { return name === 'props' ? alternateOnlyProps : null; }}];
    },
  },
  url: 'https://pimpbunny.com/zh/videos/example/',
});
assert.equal((await definition.videos('example')).length, 1, 'sources should work when initialSource is absent');

definition.getPage = async () => ({
  doc: {querySelector() { return null; }, querySelectorAll() { return []; }},
  url: 'https://pimpbunny.com/zh/videos/example/',
});
await assert.rejects(definition.videos('example'), error => error.code === 'UNSUPPORTED',
  'pages that really have no supported video source should keep a clear unsupported error');

console.log('PimpBunny search and download-address checks passed');
