// Compares the game shader with the editor. See README.md.
import { execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
const { chromium } = createRequire(import.meta.url)('playwright')
const here = import.meta.dirname, root = join(here, '../..')
const work = mkdtempSync(join(tmpdir(), 'look-parity-'))
let shader
try {
  execFileSync('glslangValidator', ['-D', '-V', '-S', 'frag', '-e', 'main', '-I' + join(root, 'GameKits/Shared'), join(here, 'parity.hlsl'), '-o', join(work, 'a.spv')], { stdio: ['ignore', 'pipe', 'inherit'] })
  shader = execFileSync('spirv-cross', [join(work, 'a.spv'), '--version', '300', '--es', '--combined-samplers-inherit-bindings'], { encoding: 'utf8' })
} finally { rmSync(work, { recursive: true, force: true }) }

const { lights, samples } = JSON.parse(readFileSync(join(root, 'Engine.Tests/Fixtures/anime-look-samples.json'), 'utf8'))
const columns = 20, data = new Float32Array(columns * 4 * samples.length)
samples.forEach((s, y) => {
  const put = (i, ...v) => data.set(v, (y * columns + i) * 4), l = lights[s.light], three = i => l.slice(i * 3, i * 3 + 3)
  for (let i = 0; i < 40; i++) data[y * columns * 4 + i] = parseInt(s.row.substr(i * 2, 2), 16) / 255
  put(10, ...three(0), l[21]); put(11, ...three(1), l[22]); put(12, ...three(2), s.soft ? 1 : 0); put(13, ...three(3), s.hairSheen)
  put(14, ...three(4), s.sss); put(15, ...three(5), s.bounce); put(16, ...three(6), s.environment)
  put(17, ...s.albedo, s.uv[0]); put(18, ...s.n, s.uv[1]); put(19, ...s.view, 0)
})
const browser = await chromium.launch()
let pixels
try {
  const page = await browser.newPage()
  pixels = await page.evaluate(({ shader, data, columns, count }) => {
    const h = Math.ceil(count / 64), c = document.createElement('canvas'), gl = c.getContext('webgl2')
    if (!gl.getExtension('EXT_color_buffer_float')) throw Error('This browser cannot draw exact numbers')
    const p = gl.createProgram()
    for (const [type, text] of [[gl.VERTEX_SHADER, '#version 300 es\nvoid main(){vec2 v=vec2(gl_VertexID&1,gl_VertexID>>1)*4.0-1.0;gl_Position=vec4(v,0,1);}'], [gl.FRAGMENT_SHADER, shader.replaceAll('mediump', 'highp')]]) {
      const s = gl.createShader(type); gl.shaderSource(s, text); gl.compileShader(s)
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(s))
      gl.attachShader(p, s)
    }
    gl.linkProgram(p); gl.useProgram(p)
    const texture = (w, h, d) => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, w, h, 0, gl.RGBA, gl.FLOAT, d); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST); return t }
    const out = texture(64, h, null)
    gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer()); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, out, 0)
    texture(columns, count, new Float32Array(data)); gl.viewport(0, 0, 64, h); gl.drawArrays(gl.TRIANGLES, 0, 3)
    const got = new Float32Array(64 * h * 4); gl.readPixels(0, 0, 64, h, gl.RGBA, gl.FLOAT, got)
    if (gl.getError()) throw Error('The graphics call failed')
    return [...got]
  }, { shader, data: [...data], columns, count: samples.length })
} finally { await browser.close() }

let worst = 0, wrong = 0
samples.forEach((s, i) => {
  let off = 0
  for (let c = 0; c < 3; c++) { const d = Math.abs(pixels[i * 4 + c] * 255 - (s.rgb >> (16 - 8 * c) & 255)); off = Math.max(off, Number.isFinite(d) ? d : 999) }
  worst = Math.max(worst, off)
  if (off > 1.5 && wrong++ < 5) console.log('Different:', JSON.stringify(s), 'shader gave', pixels.slice(i * 4, i * 4 + 3).map(v => (v * 255).toFixed(1)).join(' '))
})
console.log(`${samples.length} samples, ${wrong} more than 1.5 of 255 apart, largest difference ${worst.toFixed(2)} of 255`)
// The test suite cannot run the shader, so it checks that this is the version that passed here.
const text = readFileSync(join(root, 'GameKits/Shared/aRigAnime.hlsl'), 'utf8').replaceAll('\r', '')
if (!wrong) writeFileSync(join(root, 'Engine.Tests/Fixtures/anime-look-checked.txt'), createHash('sha256').update(text).digest('hex') + '\n')
process.exit(wrong ? 1 : 0)
