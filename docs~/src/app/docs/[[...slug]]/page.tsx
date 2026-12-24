import { source } from '@/lib/source';
import {
  DocsPage,
  DocsBody,
  DocsDescription,
  DocsTitle,
} from 'fumadocs-ui/page';
import { notFound } from 'next/navigation';
import defaultMdxComponents from 'fumadocs-ui/mdx';
import { ZoomableImage } from '@/components/ZoomableImage';
import { ShowcaseVideo } from '@/components/ShowcaseVideo';

export default async function Page(props: {
  params: Promise<{ slug?: string[] }>;
}) {
  const params = await props.params;
  const page = source.getPage(params.slug);
  if (!page) notFound();

  const data = page.data as {
    title: string;
    description?: string;
    toc: any;
    full?: boolean;
    body: React.ComponentType<{ components?: Record<string, any> }>;
  };
  const MDX = data.body;

  return (
    <DocsPage toc={data.toc} full={data.full}>
      <DocsTitle>{data.title}</DocsTitle>
      <DocsDescription>{data.description}</DocsDescription>
      <DocsBody>
        <MDX
          components={{
            ...defaultMdxComponents,
            img: (props: any) => {
              const base = process.env.NEXT_PUBLIC_BASE_PATH || '';
              const { placeholder: _p, blurDataURL: _b, blurWidth: _bw, blurHeight: _bh, src: rawSrc, ...rest } = props;
              let resolvedSrc: string | undefined;
              if (typeof rawSrc === 'string') {
                resolvedSrc =
                  rawSrc.startsWith('/') && base && !rawSrc.startsWith(base)
                    ? `${base}${rawSrc}`
                    : rawSrc;
              } else if (rawSrc && typeof rawSrc === 'object' && typeof rawSrc.src === 'string') {
                resolvedSrc = rawSrc.src;
              }
              return <ZoomableImage src={resolvedSrc} alt={rest.alt} className={rest.className ?? 'rounded-lg border'} />;
            },
            ShowcaseVideo,
          }}
        />
      </DocsBody>
    </DocsPage>
  );
}

export async function generateStaticParams() {
  return source.generateParams();
}

export async function generateMetadata(props: {
  params: Promise<{ slug?: string[] }>;
}) {
  const params = await props.params;
  const page = source.getPage(params.slug);
  if (!page) notFound();

  return {
    title: page.data.title,
    description: page.data.description,
  };
}
