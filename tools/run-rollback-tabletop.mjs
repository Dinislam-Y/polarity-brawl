#!/usr/bin/env node

import { readFile, writeFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { mkdir } from 'node:fs/promises';

const options = parseArguments(process.argv.slice(2));
const policy = json(await readFile(resolve(options.policy), 'utf8'));
const fixture = json(await readFile(resolve(options.scenarios), 'utf8'));
const versionMap = json(await readFile(resolve(options.versions), 'utf8'));
const traces = fixture.scenarios.map((scenario) => runScenario(scenario, policy, versionMap));
const deterministicPass = traces.length >= 3 && traces.every((trace) => trace.pass);
const operationalReady = versionMap.previousKnownGood.status === 'AVAILABLE'
    && policy.contacts.every((contact) => contact.assignee !== 'EXTERNAL_PENDING');
const report = {
    schemaVersion: 1,
    executedAt: fixture.executedAt,
    scenarioCount: traces.length,
    deterministicPass,
    operationalReady,
    traces,
    externalPending: operationalReady ? [] : [
        'named_contact_assignees',
        'portal_active_version',
        'previous_known_good_package_and_hash',
    ],
    pass: deterministicPass,
};
await mkdir(dirname(resolve(options.output)), { recursive: true });
await writeFile(resolve(options.output), `${JSON.stringify(report, null, 2)}\n`);
process.stdout.write(`${JSON.stringify(report, null, 2)}\n`);
if (!report.pass) process.exitCode = 1;

function runScenario(scenario, policy, versionMap) {
    const matched = policy.stopRules.find((rule) => evaluate(
        scenario.input[rule.metric] ?? 0,
        rule.operator,
        rule.threshold,
    ));
    const decision = matched?.decision ?? 'CONTINUE';
    const rollbackArtifactAvailable = versionMap.previousKnownGood.status === 'AVAILABLE';
    const trace = [
        `observe:${JSON.stringify(scenario.input)}`,
        `evaluate:${matched?.id ?? 'NO_RULE'}`,
        `decision:${decision}`,
        `preserve:${policy.dataPreservation.length}_steps`,
        `notify:${policy.communication.length}_steps`,
        rollbackArtifactAvailable
            ? `rollback:${versionMap.previousKnownGood.packageSha256}`
            : 'rollback:BLOCKED_PREVIOUS_KNOWN_GOOD_EXTERNAL_PENDING',
    ];
    return {
        id: scenario.id,
        category: scenario.category,
        matchedRule: matched?.id ?? null,
        decision,
        expectedRule: scenario.expectedRule,
        expectedDecision: scenario.expectedDecision,
        rollbackArtifactAvailable,
        trace,
        pass: matched?.id === scenario.expectedRule && decision === scenario.expectedDecision,
    };
}

function evaluate(value, operator, threshold) {
    if (operator === '>=') return value >= threshold;
    if (operator === '>') return value > threshold;
    if (operator === '===') return value === threshold;
    throw new Error(`Unsupported stop-rule operator: ${operator}`);
}

function json(text) {
    return JSON.parse(text);
}

function parseArguments(args) {
    const result = {};
    for (let index = 0; index < args.length; index += 2) {
        const key = args[index];
        const value = args[index + 1];
        if (!['--policy', '--scenarios', '--versions', '--output'].includes(key) || value === undefined) {
            throw new Error('Usage: run-rollback-tabletop.mjs --policy policy.json --scenarios scenarios.json --versions version-map.json --output report.json');
        }
        result[key.slice(2)] = value;
    }
    if (result.policy === undefined || result.scenarios === undefined
        || result.versions === undefined || result.output === undefined) {
        throw new Error('Usage: run-rollback-tabletop.mjs --policy policy.json --scenarios scenarios.json --versions version-map.json --output report.json');
    }
    return result;
}
