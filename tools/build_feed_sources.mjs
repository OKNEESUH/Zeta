#!/usr/bin/env node
import {readFile, writeFile} from 'node:fs/promises';

const root = new URL('../', import.meta.url);
const template = await readFile(new URL('tools/source-templates/feed-cms.js', root), 'utf8');
const sites = [
  {key: 'feed51cg', name: '51吃瓜网', version: '0.0.17', names: {"zh-Hant":"51吃瓜網","en":"51CG","ja":"51吃瓜網","ko":"51CG","es":"51CG","ru":"51CG","ar":"51CG"}, home: 'https://51cg1.com', domain: '51cg1.com',
    hostPattern: '^(?:www\\.)?51cg[0-9]+\\.com$', linkPattern: '(?:www\\.)?51cg[0-9]+\\.com'},
  {key: 'feedheiliao', name: '黑料网', version: '0.0.16', names: {"zh-Hant":"黑料網","en":"Heiliao","ja":"黒料網","ko":"헤이랴오","es":"Heiliao","ru":"Heiliao","ar":"Heiliao"}, homepage: 'https://155.fun', home: 'https://38xh6.kymtgldb.cc', domain: 'heiliao.com', domains: ['heiliao.com', 'lalkwynb.cc', 'drtluttz.cc', 'gyvrpzjq.cc', 'bwpbxrtft.cc', 'kymtgldb.cc', 'vlndzqyr.cc', 'xzhtkqrz.cc', 'd16nzzf8yas5n5.cloudfront.net'], archive: true,
    release: 'https://www.heiliao88.com/', releaseSelector: 'a.tz-line[href]',
    hostPattern: '^(?:www\\.)?heiliao[0-9]*\\.com$|^[a-z0-9]{4,}\\.(?:lalkwynb|drtluttz|gyvrpzjq|bwpbxrtft|kymtgldb|vlndzqyr|xzhtkqrz)\\.cc$|^d16nzzf8yas5n5\\.cloudfront\\.net$',
    linkPattern: '(?:www\\.)?heiliao[0-9]*\\.com|(?:lalkwynb|drtluttz|gyvrpzjq|bwpbxrtft|kymtgldb|vlndzqyr|xzhtkqrz)\\.cc'},
  {key: 'feedmrds', name: '每日大赛', version: '0.0.17', names: {"zh-Hant":"每日大賽","en":"MRDS","ja":"毎日大賽","ko":"매일대회","es":"MRDS","ru":"MRDS","ar":"MRDS"}, homepage: 'https://mrdsk.com', home: 'https://www.mrds66.com', domain: 'mrds66.com',
    release: 'https://mrdsk.com/', encodedRelease: true, releaseSelector: 'a[href]', hostPattern: '^(?:www\\.)?mrds[0-9]+\\.com$', linkPattern: '(?:www\\.)?mrds[0-9]+\\.com'},
];
for (const site of sites) {
  const file = new URL('assets/sources/' + site.key + '.js', root);
  const output = template.replace('__SITE_CONFIG__', JSON.stringify(site));
  if (process.argv.includes('--check')) {
    if (await readFile(file, 'utf8') !== output) throw new Error(site.key + ' 需要重新生成');
  } else {
    await writeFile(file, output);
  }
}
