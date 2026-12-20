import { ImportDirectory, ImportFileHandle } from "@/utils/importDirectory";
import { getUrl } from "@/client/api";

// 后端返回的子项结构，与 ImportBrowseController.ImportDirEntry 对应
interface BackendEntry {
  name: string;
  path: string;
  isDirectory: boolean;
}

// 取路径最后一段作为显示名；同时按 '/' 和 '\\' 切分，兼容 Windows 风格路径
function basename(p: string): string {
  const parts = p.split(/[/\\]/).filter(Boolean);
  return parts.length ? parts[parts.length - 1] : p;
}

// 构造与 File System Access API 语义一致的 NotFoundError，供 tryGetFile 区分缺失与读取失败
function createNotFoundError(name: string): Error {
  const err = new Error('文件不存在: ' + name);
  err.name = 'NotFoundError';
  return err;
}

// 读文件：
// - 只传 path 时，后端直接读该完整路径（用于 values() 里已知绝对路径的文件项）
// - 传 path(目录) + name 时，后端 Path.Combine(path, name)（用于 getFileHandle，避免前端跨平台拼路径）
async function readFile(path: string, displayName: string, name?: string): Promise<File> {
  let url = getUrl('ReadImportFileApi') + '?path=' + encodeURIComponent(path);
  if (name !== undefined) {
    url += '&name=' + encodeURIComponent(name);
  }
  console.log('[imp] readFile fetch:', url);
  const res = await fetch(url);
  if (res.status === 404) throw createNotFoundError(displayName);
  if (!res.ok) throw new Error(`读取文件失败 (${res.status}): ${displayName}`);
  return new File([await res.blob()], displayName);
}

// 基于后端 3 个接口实现的 ImportDirectory 适配器。
// 供 WebKitGTK / Photino 等没有 File System Access API 的本地宿主使用。
// absPath：目录绝对路径；name：显示名（默认取 absPath 最后一段）
export function httpImportDirectory(absPath: string, name?: string): ImportDirectory {
  let entriesPromise: Promise<BackendEntry[]> | undefined;
  const getEntries = (): Promise<BackendEntry[]> => {
    if (!entriesPromise) {
      const listUrl = getUrl('ListImportDirApi') + '?path=' + encodeURIComponent(absPath);
      console.log('[imp] listDir fetch:', listUrl);
      entriesPromise = fetch(listUrl)
        .then(async res => {
          if (res.status === 404) return [];
          if (!res.ok) throw new Error(`读取目录失败 (${res.status}): ${name ?? basename(absPath)}`);
          return await res.json() as BackendEntry[];
        })
        .catch(err => {
          entriesPromise = undefined;
          throw err;
        });
    }
    return entriesPromise;
  };

  return {
    kind: 'directory',
    name: name ?? basename(absPath),

    // 按名取目录下文件的句柄。先查目录列表校验存在性，不存在抛 NotFoundError。
    async getFileHandle(fileName: string): Promise<ImportFileHandle> {
      const entries = await getEntries();
      const lower = fileName.toLowerCase();
      const found = entries.find(child => !child.isDirectory && child.name === fileName)
        ?? entries.find(child => !child.isDirectory && child.name.toLowerCase() === lower);
      if (!found) {
        throw createNotFoundError(fileName);
      }
      return {
        kind: 'file',
        name: found.name,
        getFile: () => readFile(found.path, found.name),
      };
    },

    // 迭代目录直接子项：目录递归构造适配器，文件构造文件句柄
    async *values(): AsyncIterableIterator<ImportFileHandle | ImportDirectory> {
      const entries = await getEntries();
      for (const child of entries) {
        if (child.isDirectory) {
          yield httpImportDirectory(child.path, child.name);
        } else {
          yield {
            kind: 'file',
            name: child.name,
            // 已知子项绝对路径，只传 path 即可
            getFile: () => readFile(child.path, child.name),
          } satisfies ImportFileHandle;
        }
      }
    },
  };
}
