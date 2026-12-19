import { Resvg } from '@resvg/resvg-js'
import { readFileSync, writeFileSync } from 'node:fs'
const jobs = [
  ['icon.svg', 1024, '../mobile/assets/icon.png'],
  ['icon-foreground.svg', 1024, '../mobile/assets/android-icon-foreground.png'],
  ['icon-background.svg', 1024, '../mobile/assets/android-icon-background.png'],
  ['icon-monochrome.svg', 1024, '../mobile/assets/android-icon-monochrome.png'],
  ['splash.svg', 512, '../mobile/assets/splash-icon.png'],
  ['icon.svg', 48, '../mobile/assets/favicon.png'],
  ['icon.svg', 180, '../web/public/apple-touch-icon.png'],
  ['icon.svg', 192, '../web/public/icon-192.png'],
  ['icon.svg', 512, '../web/public/icon-512.png'],
]
for (const [src, size, out] of jobs) {
  const png = new Resvg(readFileSync(src, 'utf8'), { fitTo: { mode: 'width', value: size } }).render().asPng()
  writeFileSync(out, png)
  console.log(out, png.length)
}
