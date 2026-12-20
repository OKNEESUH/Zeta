import assert from 'node:assert/strict';
import {loadSource} from '../tools/source-runner/host.mjs';

const {def} = await loadSource('soop.js');
def.cookies = {get: async () => ({AuthTicket: 'test-session'})};

const favorite = (id, live, number) => ({
  user_id: id,
  user_nick: `Viewer ${number}`,
  is_live: live,
  broad_info: live ? [{user_id: id, broad_no: String(1000 + number), broad_title: `Live ${number}`}] : [],
});

const response = [
  ...Array.from({length: 21}, (_, index) => favorite(`offline_${index}`, false, index)),
  {user_id: 'stale_live', is_live: true, broad_info: []},
  ...Array.from({length: 25}, (_, index) => favorite(`online_${index}`, true, index)),
];
let requestedUrl = '';
def.json = async url => {
  requestedUrl = url;
  return {code: 0, data: response};
};

const firstPage = await def.following({page: 1});
assert.equal(requestedUrl, 'https://myapi.sooplive.com/api/favorite');
assert.equal(firstPage.items.length, 20, 'live followed channels after offline entries should appear on page one');
assert.equal(firstPage.items[0].id, 'online_0/1000');
assert.equal(firstPage.hasNext, true);

const secondPage = await def.following({page: 2});
assert.equal(secondPage.items.length, 5);
assert.equal(secondPage.hasNext, false);

def.cookies = {get: async () => ({})};
await assert.rejects(def.following({page: 1}), error => error.code === 'LOGIN_REQUIRED');

console.log('SOOP followed-live pagination checks passed');
