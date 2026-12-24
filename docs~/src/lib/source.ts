import { docs } from '@/.source';
import { loader } from 'fumadocs-core/source';

const rawSource = docs.toFumadocsSource() as { files: any };
export const source = loader({
  baseUrl: '/docs',
  source: {
    files: typeof rawSource.files === 'function' ? rawSource.files() : rawSource.files,
  },
});
