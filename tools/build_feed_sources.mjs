#!/usr/bin/env node
import {readFile, writeFile} from 'node:fs/promises';

const root = new URL('../', import.meta.url);
const template = await readFile(new URL('tools/source-templates/feed-cms.js', root), 'utf8');
const sites = [
  {key: 'feed51cg', name: '51吃瓜网', version: '0.0.21', names: {"zh-Hant":"51吃瓜網","en":"51CG","ja":"51吃瓜網","ko":"51CG","es":"51CG","ru":"51CG","ar":"51CG"}, home: 'https://51cg1.com', domain: '51cg1.com',
    hostPattern: '^(?:www\\.)?51cg[0-9]+\\.com$', linkPattern: '(?:www\\.)?51cg[0-9]+\\.com'},
  {key: 'feedheiliao', name: '黑料网', version: '0.0.24', names: {"zh-Hant":"黑料網","en":"Heiliao","ja":"黒料網","ko":"헤이랴오","es":"Heiliao","ru":"Heiliao","ar":"Heiliao"}, homepage: 'https://155.fun', home: 'https://9ckde.vrcqovbg.cc', domain: 'heiliao.com', domains: ['heiliao.com', '155.fun', 'heiliao88.com', 'lalkwynb.cc', 'drtluttz.cc', 'gyvrpzjq.cc', 'bwpbxrtft.cc', 'kymtgldb.cc', 'vlndzqyr.cc', 'xzhtkqrz.cc', 'awibchuz.cc', 'xxvmjszl.cc', 'vrcqovbg.cc', 'uyntpfgo.cc', 'd16nzzf8yas5n5.cloudfront.net', 'd2lll1ir9be2c8.cloudfront.net'], archive: true, browserFallback: true,
    release: 'https://www.heiliao88.com/', releaseSelector: 'a.tz-line-link[href], a.tz-line[href]',
    hostPattern: '^(?:www\\.)?heiliao[0-9]*\\.com$|^[a-z0-9-]{4,}\\.(?:lalkwynb|drtluttz|gyvrpzjq|bwpbxrtft|kymtgldb|vlndzqyr|xzhtkqrz|awibchuz|xxvmjszl|vrcqovbg|uyntpfgo)\\.cc$|^(?:d16nzzf8yas5n5|d2lll1ir9be2c8)\\.cloudfront\\.net$',
    linkPattern: '(?:www\\.)?heiliao[0-9]*\\.com|(?:lalkwynb|drtluttz|gyvrpzjq|bwpbxrtft|kymtgldb|vlndzqyr|xzhtkqrz|awibchuz|xxvmjszl|vrcqovbg|uyntpfgo)\\.cc'},
  {key: 'feedmrds', name: '每日大赛', version: '0.0.26', names: {"zh-Hant":"每日大賽","en":"MRDS","ja":"毎日大賽","ko":"매일대회","es":"MRDS","ru":"MRDS","ar":"MRDS"}, homepage: 'https://mrdsk.com', home: 'https://achieve.hvruniqxl.cc', domain: 'hvruniqxl.cc', domains: ['mrdsk.com', 'mrds66.com', 'njpfybig.cc', 'yjilduhk.cc', 'hvruniqxl.cc', 'gdfdokvw.cc', 'sisgsrvk.cc', 'wusgkxrl.cc', 'xttkmujx.cc', 'avqgiyko.cc', 'lvkcxrmm.cc'],
    release: 'https://mrdsk.com/', releaseSelector: 'a[href]', hostPattern: '^[a-z0-9-]{1,63}\\.(?:njpfybig|yjilduhk|hvruniqxl|gdfdokvw|sisgsrvk|wusgkxrl|xttkmujx|avqgiyko|lvkcxrmm)\\.cc$', linkPattern: '[a-z0-9-]+\\.(?:njpfybig|yjilduhk|hvruniqxl|gdfdokvw|sisgsrvk|wusgkxrl|xttkmujx|avqgiyko|lvkcxrmm)\\.cc', browserFallback: true},
];
for (const site of sites) {
  const file = new URL('assets/sources/' + site.key + '.js', root);
  const output = template
    .replace('__SITE_CONFIG__', JSON.stringify(site))
    .replace('__NETWORK_MODE__', site.browserFallback ? 'auto' : 'native')
    .replace('__RESOLVER_BROWSER_OPTION__', site.browserFallback ? 'browserFallback: true,\n    ' : '');
  if (process.argv.includes('--check')) {
    if (await readFile(file, 'utf8') !== output) throw new Error(site.key + ' 需要重新生成');
  } else {
    await writeFile(file, output);
  }
}
