import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';

const runtimeContext = vm.createContext({URL});
vm.runInContext(readFileSync(new URL('../assets/runtime/park_runtime.js', import.meta.url), 'utf8'), runtimeContext);
const {Park} = runtimeContext;

function sourceFixture(availableMirrors) {
  const calls = [];
  const state = {};
  const source = {
    network: {},
    store: {
      get(key) { return state[key]; },
      set(key, value) { state[key] = value; },
    },
    http: {
      async request(options) {
        const url = new URL(options.url);
        calls.push(url.origin + url.pathname);
        const home = url.pathname === '/';
        const status = home || availableMirrors.has(url.hostname) ? 200 : 403;
        return {
          status,
          ok: status >= 200 && status < 300,
          body: home ? 'site-root' : status === 200 ? 'requested detail' : 'blocked',
          url: url.href,
          headers: {},
        };
      },
    },
  };
  const resolver = Park.createDomainResolver({
    initialOrigin: 'https://origin.example',
    accept: value => ['https://mirror-a.example', 'https://mirror-b.example'].includes(value),
    discover: async () => [
      'https://mirror-a.example',
      'https://unlisted.example',
      'https://mirror-b.example',
    ],
    verify: body => body === 'site-root',
  });
  return {source, resolver, calls, state};
}

const fixture = sourceFixture(new Set(['mirror-b.example']));
const result = await fixture.resolver.request(fixture.source, '/detail/123/', {method: 'GET'});
assert.equal(result.origin, 'https://mirror-b.example');
assert.equal(result.response.body, 'requested detail');
assert.equal(fixture.state.resolvedOrigin, 'https://mirror-b.example');
assert.ok(fixture.calls.includes('https://mirror-a.example/detail/123/'));
assert.ok(fixture.calls.includes('https://mirror-b.example/detail/123/'));
assert.ok(!fixture.calls.some(url => url.startsWith('https://unlisted.example/')));

const blocked = sourceFixture(new Set());
const blockedResult = await blocked.resolver.request(blocked.source, '/detail/123/', {method: 'GET'});
assert.equal(blockedResult.origin, 'https://origin.example');
assert.equal(blockedResult.response.status, 403);
assert.equal(blocked.state.resolvedOrigin, undefined);

console.log('Official mirror path fallback checks passed');
