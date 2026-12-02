import { build } from 'esbuild';
import { createRequire } from 'node:module';
import { resolve } from 'node:path';
const require = createRequire(import.meta.url);
await build({
    entryPoints: ['src/audio.ts'],
    bundle: true,
    minify: true,
    format: 'iife',
    outfile: '../../src/GaiaDesktop.WinUI/Assets/VoiceAudio/audio.js',
    plugins: [
        {
            name: 'local-node-dependencies',
            setup(build) {
                build.onResolve({ filter: /^[\w@]/ }, (args) => ({
                    path: require.resolve(args.path, { paths: [args.resolveDir || resolve('.')] })
                }));
            }
        }
    ]
});
