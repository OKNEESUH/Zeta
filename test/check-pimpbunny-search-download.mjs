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
  html: {text(node) { return String(node?.textContent || ''); }},
};
const code = fs.readFileSync(new URL('../assets/sources/pimpbunny.js', import.meta.url), 'utf8');
vm.runInNewContext(code, {Park: park, URL}, {filename: 'pimpbunny.js'});
assert.ok(definition, 'PimpBunny should register a source');
assert.equal(definition.version, '0.0.6');
assert.equal(definition.searchFilters[0].default, 'all');

const originalListing = definition.listing;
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
const preciseSearch = await definition.search({keyword: 'heels'});
assert.match(requestedUrl, /\/zh\/search\/heels\//);
assert.deepEqual(preciseSearch.items.map(item => item.id), ['title-match'],
  'the default search should keep title and author matches');
const siteSearch = await definition.search({keyword: 'heels', filters: {match: 'site'}});
assert.deepEqual(siteSearch.items.map(item => item.id), ['tag-match', 'title-match'],
  'site related results should remain available as an option');

const makeLink = (href, title, attrs = {}) => ({
  textContent: title,
  parentElement: null,
  getAttribute(name) { return name === 'href' ? href : name === 'title' ? title : attrs[name] ?? null; },
  querySelectorAll() { return []; },
  querySelector() { return null; },
});
const pageLinks = [
  makeLink('/zh/videos/2/', 'Go to page 2', {'aria-label': 'Go to page 2'}),
  makeLink('/zh/videos/example-video/', 'Example video'),
];
assert.deepEqual(Array.from(definition.cards({querySelectorAll() { return pageLinks; }}), item => item.id), ['example-video'],
  'pagination controls must not be rendered as video cards');

const firstVideoLink = makeLink('/zh/videos/example-video/', 'Example video');
const nextPageLink = makeLink('/zh/videos/?page=2', 'Go to page 2', {'aria-label': 'Go to page 2'});
const secondVideoLink = makeLink('/zh/videos/second-video/', 'Second page video');
definition.listing = originalListing;
const makePageDoc = links => ({
  querySelectorAll(selector) {
    if (selector === 'h1, h2, h3') return [];
    if (selector === 'a[href*="/zh/videos/"]') return links;
    if (selector === 'a[aria-label="Next page"], a[aria-label^="Go to page"], a[rel="next"]')
      return links.filter(link => String(link.getAttribute('aria-label') || '').startsWith('Go to page'));
    if (selector === 'a[href]') return links;
    return [];
  },
});
definition.getPage = async value => ({
  doc: new URL(value).searchParams.get('page') === '2'
    ? makePageDoc([secondVideoLink])
    : makePageDoc([firstVideoLink, nextPageLink]),
  url: value,
});
const videoPage1 = await definition.listing('https://pimpbunny.com/zh/videos/?sort_by=post_date', {page: 1}, 'latest');
assert.equal(videoPage1.hasNext, true, 'an explicitly labeled second page should enable pagination');
assert.match(videoPage1.cursor, /page=2/);
const videoPage2 = await definition.listing('https://pimpbunny.com/zh/videos/?sort_by=post_date', {
  page: 2,
  cursor: videoPage1.cursor,
}, 'latest');
assert.deepEqual(Array.from(videoPage2.items, item => item.id), ['second-video'],
  'the second page should load different video items');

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
