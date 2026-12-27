import type { CodegenConfig } from '@graphql-codegen/cli'

// Turns the queries in src/ into TypeScript types, so a query that no longer fits the API fails the build.
const config: CodegenConfig = {
  schema: 'schema.graphql',
  documents: ['src/**/*.{ts,tsx}', '!src/gql/**'],
  generates: {
    'src/gql/': {
      preset: 'client',
      presetConfig: { fragmentMasking: false },
      config: {
        documentMode: 'string',
        enumsAsTypes: true,
        useTypeImports: true,
        scalars: { UUID: 'string', Decimal: 'number', DateTime: 'string' },
      },
    },
  },
}

export default config
