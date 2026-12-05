#!/usr/bin/env node
// Compatibility entry point; Python inspects ZIP metadata and CRC without extracting paths.
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
const target = process.argv[2];
if (target === undefined) throw new Error('Usage: validate-yandex-archive.mjs <archive.zip|build-directory>');
const result = spawnSync('python3', [fileURLToPath(new URL('./yandex_archive.py', import.meta.url)), target],
  { stdio: 'inherit' });
if (result.error) throw result.error;
process.exitCode = result.status ?? 1;
