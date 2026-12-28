import { ImportDirectory, ImportFileHandle } from "@/utils/importDirectory";

function isNotFoundError(err: unknown): boolean {
  return typeof err === 'object' && err !== null && 'name' in err && err.name === 'NotFoundError';
}

// 取目录下指定文件的句柄，仅在文件不存在（NotFoundError）时返回 undefined；
// 其他异常向上抛出，避免吞掉 ZIP 读取/解压错误。
export async function tryGetFileHandle(dir: ImportDirectory, file: string): Promise<ImportFileHandle | undefined> {
  try {
    return await dir.getFileHandle(file);
  } catch (err) {
    if (isNotFoundError(err)) return undefined;
    throw err;
  }
}

// 取目录下指定文件，仅在文件不存在（NotFoundError）时返回 undefined。
// 参数类型用 ImportDirectory 而非写死 FileSystemDirectoryHandle，
// 这样真实 handle 和各类适配器都能传进来。
export default async (dir: ImportDirectory, file: string): Promise<File | undefined> => {
  const handle = await tryGetFileHandle(dir, file);
  if (!handle) return undefined;
  try {
    return await handle.getFile();
  } catch (err) {
    if (isNotFoundError(err)) return undefined;
    throw err;
  }
};
