#!/usr/bin/env python3
"""Inspect or package an existing WebGL build. Never builds, serves or uploads."""
import argparse
import hashlib
import json
import re
import stat
import subprocess
import sys
import zipfile
from pathlib import Path

MAX_BYTES = 100_000_000
SAFE_PATH = re.compile(r"^[A-Za-z0-9_.\-/]+$")


def digest(path):
    value = hashlib.sha256()
    with path.open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            value.update(chunk)
    return value.hexdigest()


def directory_entries(root):
    entries = []
    def visit(folder):
        for path in sorted(folder.iterdir()):
            mode = path.lstat().st_mode
            is_dir = stat.S_ISDIR(mode)
            entries.append(dict(path=path.relative_to(root).as_posix() + ('/' if is_dir else ''),
                                size=path.lstat().st_size if stat.S_ISREG(mode) else 0,
                                directory=is_dir, symlink=stat.S_ISLNK(mode),
                                special=not (is_dir or stat.S_ISREG(mode))))
            if is_dir:
                visit(path)
    visit(root)
    return entries


def inspect(target):
    errors, warnings = [], []
    if target.is_symlink():
        raise ValueError('target_symlink_not_allowed')
    if target.is_dir():
        entries = directory_entries(target)
    else:
        with zipfile.ZipFile(target) as archive:
            entries = [dict(path=item.filename, size=item.file_size, directory=item.is_dir(),
                            symlink=stat.S_ISLNK(item.external_attr >> 16),
                            special=stat.S_IFMT(item.external_attr >> 16) not in (0, stat.S_IFREG, stat.S_IFDIR),
                            encrypted=bool(item.flag_bits & 1)) for item in archive.infolist()]
            # Bound decompression before checking CRC. No entry is extracted to disk.
            if sum(entry['size'] for entry in entries) <= MAX_BYTES:
                try:
                    bad = archive.testzip()
                    if bad is not None:
                        errors.append('zip_crc_failure:' + bad)
                except (RuntimeError, NotImplementedError, zipfile.BadZipFile, EOFError) as error:
                    errors.append('zip_integrity_failure:' + str(error))
    files = [entry for entry in entries if not entry['directory']]
    if sum(entry['path'] == 'index.html' for entry in files) != 1:
        errors.append('expected_exactly_one_root_index_html')
    seen = set()
    for entry in entries:
        path = entry['path']
        parts = path.rstrip('/').split('/')
        if not SAFE_PATH.fullmatch(path) or path.startswith('/') or any(part in ('', '.', '..') for part in parts):
            errors.append('unsafe_path:' + path)
        normalized = path.rstrip('/').lower()
        if normalized in seen:
            errors.append('duplicate_or_case_colliding_path:' + path)
        seen.add(normalized)
        if entry['symlink'] or entry['special']:
            errors.append('non_regular_entry:' + path)
        if entry.get('encrypted'):
            errors.append('encrypted_entry:' + path)
        if '__MACOSX' in parts or '.DS_Store' in parts:
            errors.append('packaging_junk:' + path)
        if path.endswith('.map'):
            warnings.append('source_map_present:' + path)
    total = sum(entry['size'] for entry in files)
    if total > MAX_BYTES:
        errors.append('uncompressed_size_exceeds_100_mb:' + str(total))
    return dict(pass_=not errors, target=str(target), fileCount=len(files), totalUncompressedBytes=total,
                maximumUncompressedBytes=MAX_BYTES, errors=sorted(set(errors)), warnings=sorted(set(warnings)),
                notCheckedByThisValidator=['browser_runtime', 'sdk_ads_cloud', 'yandex_draft_upload',
                                          'platform_orientation_support', 'moderation', 'owner_acceptance'])


def report_json(report):
    return json.dumps({('pass' if key == 'pass_' else key): value for key, value in report.items()}, indent=2)


def package(source, build_receipt, output):
    repo = Path(__file__).resolve().parent.parent
    def git(*args):
        return subprocess.check_output(['git', '-C', str(repo), *args], text=True).strip()
    if git('status', '--porcelain', '--untracked-files=normal'):
        raise ValueError('packaging_requires_clean_candidate')
    head = git('rev-parse', 'HEAD')
    receipt = json.loads(build_receipt.read_text())
    if receipt.get('candidateHead') != head or receipt.get('result') != 'Succeeded' or not receipt.get('outputValidated'):
        raise ValueError('build_receipt_does_not_bind_successful_current_candidate')
    if receipt.get('developmentBuild') is not False or receipt.get('workingTreeCleanAtBuildStart') is not True:
        raise ValueError('build_receipt_is_not_clean_production')
    if Path(receipt.get('outputDirectory', '')).resolve() != source:
        raise ValueError('build_receipt_source_directory_mismatch')
    report = inspect(source)
    if not report['pass_']:
        raise ValueError(report_json(report))
    actual = {entry['path']: dict(sizeBytes=str(entry['size']), sha256=digest(source / entry['path']))
              for entry in directory_entries(source) if not entry['directory']}
    expected = {entry['relativePath']: dict(sizeBytes=str(entry['sizeBytes']), sha256=entry['sha256'])
                for entry in receipt.get('files', [])}
    if not expected or expected != actual or len(expected) != len(receipt.get('files', [])):
        raise ValueError('build_files_differ_from_receipt')
    if 'publication.js' not in actual:
        raise ValueError('publication_services_script_missing')
    manifest = output.with_suffix('.receipt.json')
    if output.exists() or manifest.exists():
        raise ValueError('refusing_to_overwrite_archive_or_receipt')
    if output == source or source in output.parents or source in manifest.parents:
        raise ValueError('archive_must_be_outside_build_directory')
    output.parent.mkdir(parents=True, exist_ok=True)
    created = False
    try:
        with output.open('xb') as stream:
            created = True
            with zipfile.ZipFile(stream, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
                for relative, metadata in sorted(actual.items()):
                    data = (source / relative).read_bytes()
                    if hashlib.sha256(data).hexdigest() != metadata['sha256']:
                        raise ValueError('build_changed_during_packaging:' + relative)
                    item = zipfile.ZipInfo(relative, date_time=(2026, 1, 1, 0, 0, 0))
                    item.compress_type = zipfile.ZIP_DEFLATED
                    item.external_attr = (stat.S_IFREG | 0o644) << 16
                    archive.writestr(item, data)
        archive_report = inspect(output)
        if not archive_report['pass_']:
            raise ValueError(report_json(archive_report))
        result = dict(schema='pb-yandex-archive-v1', candidateHead=head, branch=git('branch', '--show-current'),
                      archive=str(output), archiveSha256=digest(output), archiveBytes=output.stat().st_size,
                      totalUncompressedBytes=report['totalUncompressedBytes'], files=actual,
                      buildReceiptSha256=digest(build_receipt), declaredPlatforms=[], declaredOrientations=[],
                      publicationStatus='NOT_VERIFIED', limitations=report['notCheckedByThisValidator'])
        with manifest.open('x') as stream:
            stream.write(json.dumps(result, indent=2) + '\n')
        return result
    except BaseException:
        if created:
            output.unlink(missing_ok=True)
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('target', type=Path, help='existing build directory or ZIP')
    parser.add_argument('--build-receipt', type=Path)
    parser.add_argument('--output', type=Path, help='create a ZIP and revision-bound receipt')
    args = parser.parse_args()
    if args.output is not None:
        if args.build_receipt is None or args.output.suffix.lower() != '.zip':
            parser.error('--output requires .zip and --build-receipt')
        result = package(args.target.resolve(), args.build_receipt.resolve(), args.output.resolve())
        print(json.dumps(result, indent=2))
        return 0
    report = inspect(args.target.absolute())
    print(report_json(report))
    return 0 if report['pass_'] else 1


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        print(json.dumps({'pass': False, 'error': str(error)}))
        sys.exit(1)
