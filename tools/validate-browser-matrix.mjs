#!/usr/bin/env node

import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';

const args = process.argv.slice(2);
const releaseMode = args.includes('--release');
const file = args.find((argument) => !argument.startsWith('--'));
if (file === undefined) {
    throw new Error('Usage: validate-browser-matrix.mjs matrix.json [--release]');
}
const matrix = JSON.parse(await readFile(resolve(file), 'utf8'));
const errors = validateMatrix(matrix, releaseMode);
if (errors.length > 0) {
    for (const error of errors) {
        process.stderr.write(`FAIL ${error}\n`);
    }
    process.exitCode = 1;
} else {
    const pending = matrix.environments.reduce(
        (count, environment) => count + environment.checks.filter(
            (check) => check.status === 'PENDING',
        ).length,
        0,
    );
    process.stdout.write(`PASS matrix schema; ${pending} checks remain EXTERNAL PENDING${releaseMode ? ' (release mode)' : ''}.\n`);
}

function validateMatrix(matrix, strict) {
    const errors = [];
    if (matrix === null || typeof matrix !== 'object' || Array.isArray(matrix)) {
        return ['matrix_not_object'];
    }
    if (typeof matrix.buildHash !== 'string' || matrix.buildHash.length === 0) {
        errors.push('buildHash_missing');
    }
    if (!Array.isArray(matrix.environments) || matrix.environments.length === 0) {
        errors.push('environments_missing');
        return errors;
    }
    const ids = new Set();
    for (const environment of matrix.environments) {
        if (typeof environment.id !== 'string' || environment.id.length === 0) {
            errors.push('environment_id_missing');
            continue;
        }
        if (ids.has(environment.id)) {
            errors.push(`duplicate_environment:${environment.id}`);
        }
        ids.add(environment.id);
        for (const field of ['device', 'os', 'browser', 'viewport']) {
            if (typeof environment[field] !== 'string' || environment[field].length === 0) {
                errors.push(`${environment.id}:${field}_missing`);
            }
        }
        if (!Array.isArray(environment.checks) || environment.checks.length === 0) {
            errors.push(`${environment.id}:checks_missing`);
            continue;
        }
        const checkIds = new Set();
        for (const check of environment.checks) {
            if (typeof check.id !== 'string' || check.id.length === 0) {
                errors.push(`${environment.id}:check_id_missing`);
                continue;
            }
            if (checkIds.has(check.id)) {
                errors.push(`${environment.id}:duplicate_check:${check.id}`);
            }
            checkIds.add(check.id);
            if (!['PASS', 'FAIL', 'BLOCKED', 'PENDING'].includes(check.status)) {
                errors.push(`${environment.id}:${check.id}:invalid_status`);
            }
            if (check.status === 'PASS' && (
                typeof check.evidence !== 'string'
                || check.evidence.trim().length === 0
            )) {
                errors.push(`${environment.id}:${check.id}:pass_without_evidence`);
            }
            if ((check.status === 'FAIL' || check.status === 'BLOCKED') && (
                typeof check.blocker !== 'string'
                || check.blocker.trim().length === 0
            )) {
                errors.push(`${environment.id}:${check.id}:status_without_blocker`);
            }
            if (strict && check.status !== 'PASS' && check.status !== 'BLOCKED') {
                errors.push(`${environment.id}:${check.id}:release_status_${check.status}`);
            }
        }
    }
    return errors;
}
