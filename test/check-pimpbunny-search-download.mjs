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
const props = JSON.stringify({videoId: [0, 551918], initialSource: [0, mediaUrl]});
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
assert.equal(videos.length, 1);
assert.equal(videos[0].url, mediaUrl, 'the signed address from Astro props should be preserved');
assert.equal(videos[0].format, 'mp4');
assert.equal(videos[0].quality, 720);

definition.getPage = async () => ({
  doc: {querySelector() { return null; }, querySelectorAll() { return []; }},
  url: 'https://pimpbunny.com/zh/videos/example/',
});
await assert.rejects(definition.videos('example'), error => error.code === 'UNSUPPORTED',
  'pages that really have no supported video source should keep a clear unsupported error');

console.log('PimpBunny search and download-address checks passed');
