"""把新 APK 发布到 dist 分支（update.json + app-latest.apk），供应用内更新使用。

用法：
    GH_TOKEN=... python publish-dist.py --version 0.10.4 --apk deepseek-app-replica-v0.10.4.apk

update.json 里的下载源顺序：jsDelivr（按 commit 固定，不会读到旧缓存）→ raw → 代理 → Release。
"""
import argparse
import base64
import hashlib
import json
import os
import urllib.error
import urllib.request

REPO = 'RedustUnofficial/deepseek-replica-personal'
TOKEN = os.environ['GH_TOKEN']
API = 'https://api.github.com'


def call(method, path, payload=None):
    data = json.dumps(payload).encode() if payload is not None else None
    request = urllib.request.Request(
        API + path,
        data=data,
        method=method,
        headers={
            'Authorization': 'Bearer ' + TOKEN,
            'Accept': 'application/vnd.github+json',
            'X-GitHub-Api-Version': '2022-11-28',
            'Content-Type': 'application/json',
        },
    )
    try:
        with urllib.request.urlopen(request, timeout=300) as response:
            return json.loads(response.read().decode())
    except urllib.error.HTTPError as error:
        body = error.read().decode()
        if error.code == 404 and method == 'GET':
            return None
        raise SystemExit(f'{method} {path} -> {error.code}: {body[:400]}')


def create_blob(path):
    with open(path, 'rb') as handle:
        content = base64.b64encode(handle.read()).decode()
    result = call('POST', f'/repos/{REPO}/git/blobs', {'content': content, 'encoding': 'base64'})
    return result['sha']


def create_tree(entries, base_tree=None):
    payload = {
        'tree': [
            {'path': path, 'mode': '100644', 'type': 'blob', 'sha': sha}
            for path, sha in entries.items()
        ]
    }
    if base_tree:
        payload['base_tree'] = base_tree
    return call('POST', f'/repos/{REPO}/git/trees', payload)['sha']


def commit(tree, message, parents, author):
    payload = {
        'message': message,
        'tree': tree,
        'parents': parents,
        'author': author,
        'committer': author,
    }
    return call('POST', f'/repos/{REPO}/git/commits', payload)['sha']


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--version', required=True)
    parser.add_argument('--apk', required=True)
    args = parser.parse_args()

    with open(args.apk, 'rb') as handle:
        data = handle.read()
    sha256 = hashlib.sha256(data).hexdigest()
    size = len(data)
    print(f'apk {args.apk} {size} bytes sha256={sha256}')

    author = {'name': 'RedustUnofficial', 'email': '326993701+RedustUnofficial@users.noreply.github.com'}

    # 1) 只放 APK 的提交：jsDelivr 用这个 commit 固定内容，避免分支缓存读到旧包
    apk_sha = create_blob(args.apk)
    tree1 = create_tree({'app-latest.apk': apk_sha})
    commit1 = commit(tree1, f'dist: apk v{args.version}', [], author)
    print('apk commit', commit1)

    base = f'https://raw.githubusercontent.com/{REPO}/dist/app-latest.apk'
    jsdelivr = f'https://gcore.jsdelivr.net/gh/{REPO}@{commit1}/app-latest.apk'
    jsdelivr2 = f'https://testingcf.jsdelivr.net/gh/{REPO}@{commit1}/app-latest.apk'
    manifest = {
        'version': args.version,
        'size': size,
        'sha256': sha256,
        'urls': [
            jsdelivr,
            jsdelivr2,
            base,
            f'https://gh-proxy.com/{base}',
            f'https://github.com/{REPO}/releases/download/v{args.version}/'
            f'deepseek-app-replica-v{args.version}.apk',
        ],
    }
    with open('update.json', 'w', encoding='utf-8') as handle:
        json.dump(manifest, handle, ensure_ascii=False, indent=2)

    # 2) 第二个提交：写入 update.json（引用第一个提交里的 APK）
    json_sha = create_blob('update.json')
    tree2 = create_tree({'update.json': json_sha}, base_tree=tree1)
    commit2 = commit(tree2, f'dist: update.json v{args.version}', [commit1], author)

    existing = call('GET', f'/repos/{REPO}/git/ref/heads/dist')
    if existing:
        call('PATCH', f'/repos/{REPO}/git/refs/heads/dist', {'sha': commit2, 'force': True})
    else:
        call('POST', f'/repos/{REPO}/git/refs', {'ref': 'refs/heads/dist', 'sha': commit2})
    print('dist ref ->', commit2)
    print(json.dumps(manifest, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
