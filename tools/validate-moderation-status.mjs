#!/usr/bin/env node

import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';

const args = process.argv.slice(2);
const releaseMode = args.includes('--release');
const file = args.find((argument) => !argument.startsWith('--'));
if (file === undefined) {
    throw new Error('Usage: validate-moderation-status.mjs status.json [--release]');
}
const packet = JSON.parse(await readFile(resolve(file), 'utf8'));
const errors = validate(packet, releaseMode);
if (errors.length > 0) {
    for (const error of errors) {
        process.stderr.write(`FAIL ${error}\n`);
    }
    process.exitCode = 1;
} else {
    const pending = packet.items.filter((item) => item.status === 'PENDING').length;
    process.stdout.write(`PASS moderation packet schema; ${pending} items remain EXTERNAL PENDING.\n`);
}

function validate(packet, strict) {
    const errors = [];
    if (packet === null || typeof packet !== 'object' || Array.isArray(packet)) {
        return ['packet_not_object'];
    }
    if (!/^\d{4}-\d{2}-\d{2}T/.test(packet.sourceCheckedAt ?? '')) {
        errors.push('sourceCheckedAt_invalid');
    }
    if (!Array.isArray(packet.items) || packet.items.length === 0) {
        errors.push('items_missing');
        return errors;
    }
    const ids = new Set();
    for (const item of packet.items) {
        if (typeof item.id !== 'string' || item.id.length === 0 || ids.has(item.id)) {
            errors.push(`invalid_or_duplicate_id:${String(item.id)}`);
            continue;
        }
        ids.add(item.id);
        if (!['PASS', 'FAIL', 'BLOCKED', 'PENDING', 'NOT_APPLICABLE'].includes(item.status)) {
            errors.push(`${item.id}:invalid_status`);
        }
        if (item.status === 'PASS' && (
            typeof item.evidence !== 'string'
            || item.evidence.trim().length === 0
        )) {
            errors.push(`${item.id}:pass_without_evidence`);
        }
        if ((item.status === 'FAIL' || item.status === 'BLOCKED') && (
            typeof item.blocker !== 'string'
            || item.blocker.trim().length === 0
        )) {
            errors.push(`${item.id}:status_without_blocker`);
        }
        if (strict && item.required !== false && !['PASS', 'NOT_APPLICABLE'].includes(item.status)) {
            errors.push(`${item.id}:release_status_${item.status}`);
        }
    }
    if (strict) {
        const submission = Date.parse(packet.submissionAt ?? '');
        const checked = Date.parse(packet.sourceCheckedAt ?? '');
        if (!Number.isFinite(submission) || !Number.isFinite(checked)) {
            errors.push('release_dates_missing');
        } else if (submission < checked || submission - checked > 48 * 60 * 60 * 1000) {
            errors.push('requirements_check_not_within_48_hours');
        }
        if (typeof packet.ownerSignature !== 'string' || packet.ownerSignature.trim().length === 0) {
            errors.push('owner_signature_missing');
        }
        if (typeof packet.verifierSignature !== 'string' || packet.verifierSignature.trim().length === 0) {
            errors.push('verifier_signature_missing');
        }
    }
    return errors;
}
