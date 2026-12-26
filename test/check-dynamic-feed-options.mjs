import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';

const keys = ['feed51cg', 'feedheiliao', 'feedmrds'];
for (const key of keys) {
  let definition;
  const park = {
    register(value) { definition = value; },
    createDomainResolver() { return {request: async () => { throw new Error('unexpected network request'); }}; },
    error(code, message) { return Object.assign(new Error(message), {code}); },
  };
  const code = fs.readFileSync(new URL(`../assets/sources/${key}.js`, import.meta.url), 'utf8');
  const site = JSON.parse(code.match(/const SITE = (.*);/)[1]);
  park.url = {
    parse(value, base, domains) {
      try {
        const parsed = new URL(value, base);
        const allowed = !domains || domains.some(domain => parsed.hostname === domain || parsed.hostname.endsWith('.' + domain));
        return parsed.protocol === 'https:' && allowed ? parsed : null;
      } catch { return null; }
    },
  };
  vm.runInNewContext(code, {Park: park}, {filename: `${key}.js`});
  assert.ok(definition, `${key} should register a source`);
  for (const filter of ['category', 'tag']) {
    const feed = definition.feeds.find(item => item.key === filter);
    const option = feed.options.find(item => item.key === filter);
    assert.equal(option.type, 'select', `${key}/${filter} should match the desktop control`);
    const choice = filter === 'category' ? '/category/example/' : '/tag/example/';
    const choices = [{value: choice, label: 'Example'}];
    const reachedListing = new Error('listing request reached');
    definition.catalog = async () => choices;
    definition.document = async () => { throw reachedListing; };

    await assert.rejects(definition.feed.call(definition, filter, {
      page: 1, options: {tagPage: 1, [filter]: choice},
    }), error => error === reachedListing, `${key}/${filter} should accept the desktop's single value`);

    await assert.rejects(definition.feed.call(definition, filter, {
      page: 1, options: {tagPage: 1, [filter]: [choice]},
    }), error => error === reachedListing, `${key}/${filter} should retain compatibility with saved arrays`);
  }

  let requestedPath = '';
  definition.document = async path => { requestedPath = path; return {}; };
  definition.cards = (_doc, page) => ({items: [{id: 'example'}], page, hasNext: false});
  const tagPage = await definition.searchLink.call(definition, new URL('/tag/example/', site.home).href, {page: 1});
  assert.equal(requestedPath, '/tag/example/', `${key} should accept tag links on its declared mirror domains`);
  assert.equal(tagPage.items[0].id, 'example');
}

let tubeSafari;
const tubePark = {
  register(value) { tubeSafari = value; },
  error(code, message) { return Object.assign(new Error(message), {code}); },
  enableUpdateSubscriptions() {},
};
vm.runInNewContext(fs.readFileSync(new URL('../assets/sources/tubesafari.js', import.meta.url), 'utf8'), {Park: tubePark}, {filename: 'tubesafari.js'});
tubeSafari.getPage = async () => { throw tubePark.error('NOT_FOUND', 'category removed'); };
const removedCategory = await tubeSafari.feed('categories', {page: 1, options: {category: 'cartoon'}});
assert.equal(removedCategory.items.length, 0, 'a removed public category should display an empty list');
assert.equal(removedCategory.page, 1);
assert.equal(removedCategory.hasNext, false);

console.log('Dynamic feed filters and removed-category checks passed');
