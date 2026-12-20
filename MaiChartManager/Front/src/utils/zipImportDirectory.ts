import { BlobReader, BlobWriter, ZipReader, type Entry, type FileEntry } from '@zip.js/zip.js';
import type { ImportDirectory, ImportFileHandle } from '@/utils/importDirectory';

// 压缩包内谱面文件已加密，交由调用方映射为本地化错误提示
export class ZipEncryptedError extends Error {
  constructor(message = 'Encrypted ZIP archive') {
    super(message);
    this.name = 'ZipEncryptedError';
  }
}

export interface OpenedZipCharts {
  dirs: ImportDirectory[];
  close: () => Promise<void>;
}

interface LowerFileRef {
  name: string;
  entry: FileEntry;
}

interface ZipDirNode {
  name: string;
  files: Map<string, FileEntry>;
  filesLower: Map<string, LowerFileRef>;
  dirs: Map<string, ZipDirNode>;
}

const FALLBACK_ENCODINGS = ['utf-8', 'gb18030', 'shift_jis'] as const;

export function isZipFileName(name: string): boolean {
  return name.toLowerCase().endsWith('.zip');
}

// 部分工具打包时未设置 UTF-8 标志位，zip.js 会按 cp437 解码导致中文/日文路径乱码
function decodeZipFilename(value: Uint8Array, encoding: string): string | undefined {
  if (encoding.trim().toLowerCase() !== 'cp437') return undefined;
  for (const candidate of FALLBACK_ENCODINGS) {
    try {
      return new TextDecoder(candidate, { fatal: true }).decode(value);
    } catch {
      // 运行环境不支持该编码或字节序列非法时继续尝试下一个编码
    }
  }
  return undefined;
}

function parseZipEntryPath(filename: string): string[] | null {
  const parts = filename.replace(/\\/g, '/').split('/').filter(part => part.length > 0 && part !== '.');
  if (!parts.length) return null;
  if (parts.some(part => part === '..' || part === '__MACOSX')) return null;
  // 忽略 macOS 打包附带的 AppleDouble 元数据文件
  if (parts[parts.length - 1].startsWith('._')) return null;
  return parts;
}

function stripZipExtension(name: string): string {
  const stripped = name.replace(/\.zip$/i, '').trim();
  return stripped || name || 'zip';
}

function makeNode(name: string): ZipDirNode {
  return {
    name,
    files: new Map(),
    filesLower: new Map(),
    dirs: new Map(),
  };
}

function collectChartDirs(node: ZipDirNode): ZipDirNode[] {
  // 当前目录已包含 maidata.txt 时不再向子目录递归，避免把附带子目录或备份目录当成独立谱面
  if (node.filesLower.has('maidata.txt')) {
    return [node];
  }
  const result: ZipDirNode[] = [];
  const children = Array.from(node.dirs.values()).sort((a, b) => a.name.localeCompare(b.name));
  for (const child of children) {
    result.push(...collectChartDirs(child));
  }
  return result;
}

function isFileEntry(entry: Entry): entry is FileEntry {
  return !entry.directory && 'getData' in entry && !entry.filename.endsWith('/') && !entry.filename.endsWith('\\');
}

function hasEncryptedFile(node: ZipDirNode): boolean {
  for (const entry of node.files.values()) {
    if (entry.encrypted) return true;
  }
  return false;
}

class ZipFileHandleAdapter implements ImportFileHandle {
  readonly kind = 'file' as const;
  private cached?: Promise<File>;

  constructor(
    readonly name: string,
    private readonly entry: FileEntry,
  ) {}

  getFile(): Promise<File> {
    if (!this.cached) {
      this.cached = this.entry.getData(new BlobWriter())
        .then(blob => new File([blob], this.name))
        .catch(err => {
          this.cached = undefined;
          throw err;
        });
    }
    return this.cached;
  }
}

class ZipDirectoryAdapter implements ImportDirectory {
  readonly kind = 'directory' as const;

  constructor(private readonly node: ZipDirNode) {}

  get name(): string {
    return this.node.name;
  }

  async getFileHandle(name: string): Promise<ImportFileHandle> {
    const exact = this.node.files.get(name);
    if (exact) {
      return new ZipFileHandleAdapter(name, exact);
    }
    const lower = this.node.filesLower.get(name.toLowerCase());
    if (lower) {
      return new ZipFileHandleAdapter(lower.name, lower.entry);
    }
    // 对齐 File System Access API 的语义：找不到时抛 NotFoundError，由 tryGetFile 兜住
    const err = new Error(`未找到文件: ${name}`);
    err.name = 'NotFoundError';
    throw err;
  }

  async *values(): AsyncIterableIterator<ImportFileHandle | ImportDirectory> {
    for (const [name, entry] of this.node.files) {
      yield new ZipFileHandleAdapter(name, entry);
    }
    for (const child of this.node.dirs.values()) {
      yield new ZipDirectoryAdapter(child);
    }
  }
}

export async function openZipImportCharts(zipFile: File): Promise<OpenedZipCharts> {
  const zipReader = new ZipReader(new BlobReader(zipFile), { decodeText: decodeZipFilename });
  let closed = false;
  const close = async () => {
    if (closed) return;
    closed = true;
    await zipReader.close();
  };

  try {
    const entries = await zipReader.getEntries();
    const root = makeNode(stripZipExtension(zipFile.name));

    for (const entry of entries) {
      if (!isFileEntry(entry)) continue;
      const parts = parseZipEntryPath(entry.filename);
      if (!parts) continue;

      const fileName = parts[parts.length - 1];
      const dirParts = parts.slice(0, -1);
      let cursor = root;
      for (const part of dirParts) {
        let next = cursor.dirs.get(part);
        if (!next) {
          next = makeNode(part);
          cursor.dirs.set(part, next);
        }
        cursor = next;
      }
      cursor.files.set(fileName, entry);
      cursor.filesLower.set(fileName.toLowerCase(), { name: fileName, entry });
    }

    const chartNodes = collectChartDirs(root);
    // 在进入 prepareFolder 前提前检测加密文件，避免异常被 tryGetFile 吞掉
    if (chartNodes.some(hasEncryptedFile)) {
      await close();
      throw new ZipEncryptedError();
    }

    return {
      dirs: chartNodes.map(node => new ZipDirectoryAdapter(node)),
      close,
    };
  } catch (err) {
    await close().catch(() => {});
    throw err;
  }
}
