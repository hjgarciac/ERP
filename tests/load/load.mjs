// Prepara el ambiente de carga, corre k6 y guarda lo medido. Uso en README.md.
import { execFileSync, spawnSync } from 'node:child_process';
import { createHash, createSign, generateKeyPairSync } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const COMPOSE = path.join(ROOT, 'deploy/load/compose.yaml');
const WORK = process.env.LOAD_WORK ?? path.join(ROOT, 'artifacts/load');
const APPS = process.env.LOAD_APPS ?? path.join(WORK, 'apps');
const ISSUER = 'http://stubs/realms/erp';
const SNAPSHOT = 'erp-load_snapshot';
const env = { ...process.env, LOAD_WORK: WORK, LOAD_APPS: APPS, MSYS_NO_PATHCONV: '1' };

const [command, ...rest] = process.argv.slice(2);
const options = Object.fromEntries(rest.join(' ').split('--').filter(Boolean).map((o) => {
  const [name, ...value] = o.trim().split(' ');
  return [name, value.join(' ') || true];
}));

const docker = (args, extra = {}) => {
  const result = spawnSync('docker', args, { stdio: 'inherit', env, ...extra });
  if (result.status !== 0 && !extra.allowFailure) {
    throw new Error(`docker ${args.slice(0, 6).join(' ')}… terminó con ${result.status}`);
  }
  return result;
};
const compose = (args, extra) => docker(['compose', '-f', COMPOSE, ...args], extra);
const psql = (sql, database = 'erp_shard_01') => execFileSync(
  'docker', ['compose', '-f', COMPOSE, 'exec', '-T', 'postgres', 'psql', '-X', '-q', '-U', 'postgres', '-d', database, '-At', '-F', '\t', '-c', sql],
  { env, encoding: 'utf8' }).trim();
const tool = (name, ...args) => compose(['run', '--rm', 'tools', 'dotnet', `/apps/Erp.${name}/Erp.${name}.dll`, ...args]);
const services = ['postgres', 'redis', 'rabbitmq', 'minio', 'stubs', 'observability'];

const commands = {
  /** Compila en Release lo que se va a medir. */
  publish() {
    for (const project of ['src/Host/Erp.Api', 'src/Host/Erp.Worker', 'tools/Erp.Migrator', 'tools/Erp.Seeder']) {
      const result = spawnSync('dotnet', ['publish', project, '-c', 'Release', '-v', 'q', '-nologo', '-o', path.join(APPS, path.basename(project))], { cwd: ROOT, stdio: 'inherit' });
      if (result.status !== 0) {
        throw new Error(`No compiló ${project}.`);
      }
    }
  },

  /** Base vacía, migraciones, tenants y una copia para volver a este punto antes de cada medición. */
  prepare() {
    fs.mkdirSync(path.join(WORK, 'oidc'), { recursive: true });
    compose(['--profile', 'apps', 'down', '-v']);
    compose(['up', '-d', '--wait', ...services]);
    tool('Migrator', 'up');
    // Solo mientras se siembra: es un ambiente desechable y así tarda la mitad.
    psql('ALTER ROLE erp_app SET synchronous_commit = off');
    const common = ['--stock', '1000000', '--plan', 'corporate', '--package', 'co'];
    tool(
      'Seeder', '--tenants', String(options.tenants ?? 1000), '--concurrent', '16', '--lines', '1000', '--products', '200', '--customers', '50', '--days', '10',
      ...common, '--operable', '/work/tenants.json');
    tool('Seeder', '--tenants', '1', '--parallelism', '6', '--lines', String(options.lines ?? 2_000_000), ...common, '--operable', '/work/large.json');
    psql('ALTER ROLE erp_app RESET synchronous_commit');
    commands.snapshot();
  },

  snapshot() {
    compose(['--profile', 'apps', 'stop']);
    docker(['volume', 'rm', '-f', SNAPSHOT]);
    copyVolume('erp-load_postgres-data', SNAPSHOT);
  },

  /** Vuelve a los datos recién sembrados: sin lo que dejaron las corridas anteriores ni sus colas. */
  restore() {
    compose(['--profile', 'apps', 'down']);
    docker(['volume', 'rm', 'erp-load_postgres-data']);
    copyVolume(SNAPSHOT, 'erp-load_postgres-data');
  },

  async run() {
    const name = String(options.name ?? 'run');
    const results = path.join(WORK, 'results', name);
    fs.mkdirSync(results, { recursive: true });
    writeKeys();
    compose(['up', '-d', '--wait', ...services]);
    tool('Migrator', 'up');
    compose(['--profile', 'apps', 'up', '-d', '--force-recreate', 'api', 'worker']);
    await ready();
    writeTokens();
    psql('CREATE EXTENSION IF NOT EXISTS pg_stat_statements; SELECT pg_stat_statements_reset()');
    const settings = Object.entries(options).filter(([key]) => key === key.toUpperCase()).flatMap(([key, value]) => ['-e', `${key}=${value}`]);
    const k6 = compose(
      ['run', '--rm', ...settings, 'k6', 'run', '--quiet', '--summary-export', `/work/results/${name}/summary.json`, `/scripts/${options.script ?? 'month-end.js'}`],
      { allowFailure: true });
    fs.writeFileSync(path.join(results, 'statements.tsv'), psql(STATEMENTS));
    // 99: no se cumplió algún objetivo. Lo demás es que la prueba no corrió.
    process.exitCode = k6.status;
    console.log(`Resultados en ${results}`);
  },

  /** Tokens nuevos sin reiniciar nada, para seguir probando a mano. */
  tokens() {
    writeTokens();
  },

  down() {
    compose(['--profile', 'apps', 'down', '-v']);
    docker(['volume', 'rm', '-f', SNAPSHOT]);
  },
};

const STATEMENTS = `
  SELECT round((100 * total_exec_time / sum(total_exec_time) OVER ())::numeric, 1), calls, round(total_exec_time), round(mean_exec_time::numeric, 2), round(max_exec_time),
         round(shared_blks_hit::numeric / calls), rows, toplevel, regexp_replace(left(query, 1500), '\\s+', ' ', 'g')
    FROM pg_stat_statements WHERE userid = 'erp_app'::regrole ORDER BY total_exec_time DESC LIMIT 60`;

function copyVolume(from, to) {
  docker(['volume', 'create', '--label', `com.docker.compose.project=erp-load`, '--label', `com.docker.compose.volume=${to.replace('erp-load_', '')}`, to]);
  docker(['run', '--rm', '-v', `${from}:/from:ro`, '-v', `${to}:/to`, 'postgres:17-alpine', 'cp', '-a', '/from/.', '/to/']);
}

/** Emisor de tokens de mentira: nginx sirve la clave pública y aquí se firma. La clave nace y muere con el ambiente. */
function writeKeys() {
  const folder = path.join(WORK, 'oidc/realms/erp');
  const keyFile = path.join(WORK, 'signing-key.pem');
  fs.mkdirSync(path.join(folder, '.well-known'), { recursive: true });
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  fs.writeFileSync(keyFile, privateKey.export({ type: 'pkcs8', format: 'pem' }));
  fs.writeFileSync(path.join(folder, 'certs'), JSON.stringify({ keys: [{ ...publicKey.export({ format: 'jwk' }), kid: 'load', use: 'sig', alg: 'RS256' }] }));
  fs.writeFileSync(path.join(folder, '.well-known/openid-configuration'), JSON.stringify({ issuer: ISSUER, jwks_uri: `${ISSUER}/certs` }));
}

/** Un token por administrador, con la vida máxima que acepta la Api: 15 minutos. */
function writeTokens() {
  const key = fs.readFileSync(path.join(WORK, 'signing-key.pem'));
  const encode = (value) => Buffer.from(JSON.stringify(value)).toString('base64url');
  const now = Math.floor(Date.now() / 1000);
  for (const file of ['tenants.json', 'large.json']) {
    const list = JSON.parse(fs.readFileSync(path.join(WORK, file), 'utf8')).map((tenant) => {
      const content = `${encode({ alg: 'RS256', typ: 'JWT', kid: 'load' })}.${encode({
        sub: tenant.administrator, tenant_id: tenant.tenant, preferred_username: `load-${createHash('sha256').update(tenant.tenant).digest('hex').slice(0, 8)}`,
        iat: now, nbf: now, exp: now + 900, iss: ISSUER, aud: 'erp-api',
      })}`;
      return { ...tenant, token: `${content}.${createSign('RSA-SHA256').update(content).sign(key, 'base64url')}` };
    });
    fs.writeFileSync(path.join(WORK, file), JSON.stringify(list));
  }
}

async function ready() {
  for (let attempt = 0; attempt < 90; attempt++) {
    // Docker acepta la conexión antes que la Api y puede dejarla a medias: la espera siempre termina con el reloj.
    const pause = new Promise((resolve) => setTimeout(resolve, 1000));
    const answer = await Promise.race([fetch('http://127.0.0.1:15080/health/ready').catch(() => null), pause]);
    if (answer?.ok) {
      return;
    }
    await pause;
  }
  throw new Error('La Api no quedó lista. Mire: docker compose -f deploy/load/compose.yaml logs api');
}

if (!commands[command]) {
  console.log(`Uso: node tests/load/load.mjs ${Object.keys(commands).join(' | ')}`);
  process.exitCode = 1;
} else {
  await commands[command]();
}
