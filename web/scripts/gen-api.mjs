// Genera el cliente tipado de la Api a partir de su documento OpenAPI.
//
//   npm run gen:api       1) exporta el documento desde Erp.Api (dotnet build con generación en build), versionado en
//                            src/Host/Erp.Api/openapi/Erp.Api.json, y 2) genera src/shared/api/schema.gen.ts.
//   npm run gen:api:ts    solo el paso 2, desde el documento ya versionado (no requiere el SDK de .NET).
//
// Opciones: --skip-export   no ejecuta dotnet build.
//           --check         falla si schema.gen.ts no coincide con el documento (útil en CI).
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import openapiTS, { astToString } from 'openapi-typescript';

const webDir = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const repoDir = resolve(webDir, '..');
const apiProject = join(repoDir, 'src', 'Host', 'Erp.Api');
const documentPath = join(apiProject, 'openapi', 'Erp.Api.json');
const outputPath = join(webDir, 'src', 'shared', 'api', 'schema.gen.ts');

const args = new Set(process.argv.slice(2));
const skipExport = args.has('--skip-export');
const check = args.has('--check');

if (!skipExport) {
  console.log('Exportando el documento OpenAPI de Erp.Api (dotnet build)...');
  // Fuera de la carpeta del repo: evita bloqueos de archivos en carpetas sincronizadas (OneDrive, Drive...).
  const artifacts = join(tmpdir(), 'erp-openapi-build');
  const result = spawnSync(
    'dotnet',
    ['build', apiProject, '-p:OpenApiGenerateDocumentsOnBuild=true', '--artifacts-path', artifacts, '-v', 'quiet', '-nologo'],
    // Development: la Api valida su configuración (Keycloak) al construirse; GetDocument la levanta sin escuchar HTTP.
    { stdio: 'inherit', env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development' }, shell: process.platform === 'win32' },
  );
  if (result.status !== 0) {
    console.error('dotnet build falló. Usa "npm run gen:api:ts" para generar desde el documento versionado.');
    process.exit(result.status ?? 1);
  }
}

if (!existsSync(documentPath)) {
  console.error(`No existe ${documentPath}. Ejecuta "npm run gen:api" con el SDK de .NET instalado.`);
  process.exit(1);
}

const ast = await openapiTS(new URL(`file:///${documentPath.replaceAll('\\', '/')}`), {
  // Los formatos (uuid, date-time) siguen siendo string: el JSON no los convierte.
  defaultNonNullable: false,
});
const header = [
  '// ARCHIVO GENERADO por web/scripts/gen-api.mjs desde src/Host/Erp.Api/openapi/Erp.Api.json.',
  '// No editar a mano: ejecutar "npm run gen:api".',
  '',
].join('\n');
const content = header + astToString(ast);

if (check) {
  const current = existsSync(outputPath) ? readFileSync(outputPath, 'utf8') : '';
  if (current.replaceAll('\r\n', '\n') !== content.replaceAll('\r\n', '\n')) {
    console.error('schema.gen.ts está desactualizado: ejecuta "npm run gen:api" y versiona el resultado.');
    process.exit(1);
  }
  console.log('schema.gen.ts está al día.');
} else {
  writeFileSync(outputPath, content, 'utf8');
  console.log(`Generado ${outputPath}`);
}
