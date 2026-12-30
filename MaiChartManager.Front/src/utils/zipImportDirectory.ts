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

export const ZIP_IMPORT_EXTENSIONS = ['.zip', '.adx'] as const;
export const ZIP_IMPORT_ACCEPT = ZIP_IMPORT_EXTENSIONS.join(',');

export function isZipFileName(name: string): boolean {
  const lower = name.toLowerCase();
  return ZIP_IMPORT_EXTENSIONS.some(ext => lower.endsWith(ext));
}

function canDecodeStrict(encoding: string, bytes: Uint8Array): boolean {
  try {
    new TextDecoder(encoding, { fatal: true }).decode(bytes);
    return true;
  } catch {
    return false;
  }
}

function scoreGbkBytes(bytes: Uint8Array): number {
  let score = 0;
  for (let i = 0; i < bytes.length;) {
    const b = bytes[i];
    if (b < 0x80) {
      i++;
      continue;
    }
    if (i + 1 >= bytes.length) return -1e9;
    const b2 = bytes[i + 1];
    // GB2312 常用汉字/符号区: 0xA1-0xF7 + 0xA1-0xFE
    if (b >= 0xa1 && b <= 0xf7 && b2 >= 0xa1 && b2 <= 0xfe) {
      score += 3;
      i += 2;
    } else if (b >= 0x81 && b <= 0xfe && b2 >= 0x40 && b2 <= 0xfe && b2 !== 0x7f) {
      // GBK 扩展生僻字区
      score -= 1;
      i += 2;
    } else if (
      b >= 0x81 && b <= 0xfe
      && b2 >= 0x30 && b2 <= 0x39
      && i + 3 < bytes.length
      && bytes[i + 2] >= 0x81 && bytes[i + 2] <= 0xfe
      && bytes[i + 3] >= 0x30 && bytes[i + 3] <= 0x39
    ) {
      // GB18030 四字节区
      score -= 1;
      i += 4;
    } else {
      return -1e9;
    }
  }
  return score;
}

function scoreShiftJisBytes(bytes: Uint8Array): number {
  let score = 0;
  for (let i = 0; i < bytes.length;) {
    const b = bytes[i];
    if (b < 0x80) {
      i++;
      continue;
    }
    // 半角片假名 (0xA1-0xDF)：GBK 字节误按 Shift_JIS 解码时的常见特征
    if (b >= 0xa1 && b <= 0xdf) {
      score -= 3;
      i++;
      continue;
    }
    if (i + 1 >= bytes.length) return -1e9;
    const b2 = bytes[i + 1];
    const validTrail = (b2 >= 0x40 && b2 <= 0x7e) || (b2 >= 0x80 && b2 <= 0xfc);
    if (!validTrail) return -1e9;
    // Shift_JIS 常用区：0x81-0x9F（全角符号/假名/JIS 第一水准常用汉字）
    if (b >= 0x81 && b <= 0x9f) {
      if ((b === 0x82 && b2 >= 0x9f && b2 <= 0xf1) || (b === 0x83 && b2 >= 0x40 && b2 <= 0x96)) {
        score += 4;
      } else {
        score += 3;
      }
      i += 2;
    } else if (b >= 0xe0 && b <= 0xef) {
      // JIS 第二水准汉字
      score += 1;
      i += 2;
    } else {
      score -= 1;
      i += 2;
    }
  }
  return score;
}

// 部分工具打包时未设置 UTF-8 标志位，zip.js 会按 cp437 解码导致中文/日文路径乱码
function detectLegacyEncoding(sample: Uint8Array): string | null {
  if (canDecodeStrict('utf-8', sample)) return 'utf-8';
  const gbkOk = canDecodeStrict('gb18030', sample);
  const sjisOk = canDecodeStrict('shift_jis', sample);
  if (gbkOk && !sjisOk) return 'gb18030';
  if (sjisOk && !gbkOk) return 'shift_jis';
  if (!gbkOk && !sjisOk) return null;
  // GB18030 覆盖了大量合法 Shift_JIS 字节，两者均通过时用常用字区间得分区分
  return scoreShiftJisBytes(sample) > scoreGbkBytes(sample) ? 'shift_jis' : 'gb18030';
}

function resolveEntryFilenames(entries: Entry[]): Map<Entry, string> {
  const result = new Map<Entry, string>();
  const decoders = new Map<string, TextDecoder>();

  for (const entry of entries) {
    if (entry.filenameUTF8 || !entry.rawFilename.some(b => b >= 0x80)) continue;
    // 按条目独立检测编码，避免单个异常字节或混合编码包拖垮整包文件名
    const encoding = detectLegacyEncoding(entry.rawFilename);
    if (!encoding) continue;

    let decoder = decoders.get(encoding);
    if (!decoder) {
      decoder = new TextDecoder(encoding);
      decoders.set(encoding, decoder);
    }
    try {
      result.set(entry, decoder.decode(entry.rawFilename));
    } catch {
      // 单条解码失败时回退到 zip.js 默认文件名
    }
  }
  return result;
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
  const lower = name.toLowerCase();
  const ext = ZIP_IMPORT_EXTENSIONS.find(e => lower.endsWith(e));
  const stripped = (ext ? name.slice(0, -ext.length) : name).trim();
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

function isFileEntry(entry: Entry, filename: string): entry is FileEntry {
  return !entry.directory && 'getData' in entry && !filename.endsWith('/') && !filename.endsWith('\\');
}

function hasEncryptedFile(node: ZipDirNode): boolean {
  for (const entry of node.files.values()) {
    if (entry.encrypted) return true;
  }
  return false;
}

class ZipFileHandleAdapter implements ImportFileHandle {
  readonly kind = 'file' as const;

  constructor(
    readonly name: string,
    private readonly entry: FileEntry,
  ) {}

  // 不缓存解压结果：导入流程按需读取一次，上传结束后即可释放大媒体文件内存
  // 开启 CRC 校验，确保损坏条目抛出异常而非静默产出脏数据
  async getFile(): Promise<File> {
    const blob = await this.entry.getData(new BlobWriter(), { checkSignature: true });
    return new File([blob], this.name);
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
  const zipReader = new ZipReader(new BlobReader(zipFile));
  let closed = false;
  const close = async () => {
    if (closed) return;
    closed = true;
    await zipReader.close();
  };

  try {
    const entries = await zipReader.getEntries();
    const resolvedNames = resolveEntryFilenames(entries);
    const root = makeNode(stripZipExtension(zipFile.name));

    for (const entry of entries) {
      const filename = resolvedNames.get(entry) ?? entry.filename;
      if (!isFileEntry(entry, filename)) continue;
      const parts = parseZipEntryPath(filename);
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
