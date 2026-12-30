/* eslint-disable */
/* tslint:disable */
/*
 * ---------------------------------------------------------------
 * ## THIS FILE WAS GENERATED VIA SWAGGER-TYPESCRIPT-API        ##
 * ##                                                           ##
 * ## AUTHOR: acacode                                           ##
 * ## SOURCE: https://github.com/acacode/swagger-typescript-api ##
 * ---------------------------------------------------------------
 */

export enum VerifyStatus {
  NotFound = "NotFound",
  InvalidKeyId = "InvalidKeyId",
  InvalidSignature = "InvalidSignature",
  Valid = "Valid",
}

export enum StorePurchaseStatus {
  Succeeded = "Succeeded",
  AlreadyPurchased = "AlreadyPurchased",
  NotPurchased = "NotPurchased",
  NetworkError = "NetworkError",
  ServerError = "ServerError",
}

export enum ShiftMethod {
  Legacy = "Legacy",
  Bar = "Bar",
  NoShift = "NoShift",
}

export enum ResourceSourceSelectionMode {
  None = "None",
  Automatic = "Automatic",
  Manual = "Manual",
  Tie = "Tie",
}

export enum ResourceJunctionStatus {
  Ready = "Ready",
  Created = "Created",
  AlreadyLinked = "AlreadyLinked",
  Removed = "Removed",
  SourceMissing = "SourceMissing",
  TargetRootMissing = "TargetRootMissing",
  Conflict = "Conflict",
  WrongTarget = "WrongTarget",
  Failed = "Failed",
  Unsupported = "Unsupported",
}

export enum PubKeyId {
  None = "None",
  Local = "Local",
  CI = "CI",
}

export enum PresentMonitorState {
  Stopped = "Stopped",
  WaitingForGame = "WaitingForGame",
  Background = "Background",
  HardwareDirect = "HardwareDirect",
  DwmComposed = "DwmComposed",
}

export enum PresentMonitorEventLevel {
  Neutral = "Neutral",
  Success = "Success",
  Warning = "Warning",
  Info = "Info",
  Accent = "Accent",
}

export enum PresentMonitorEventKind {
  Monitor = "Monitor",
  Process = "Process",
  Window = "Window",
  Display = "Display",
  PresentMode = "PresentMode",
}

export enum PresentModeCategory {
  Unknown = "Unknown",
  HardwareDirect = "HardwareDirect",
  DwmComposed = "DwmComposed",
}

export enum MovieCodec {
  ForceH264 = "ForceH264",
  ForceVP9 = "ForceVP9",
}

export enum MessageLevel {
  Info = "Info",
  Warning = "Warning",
  Fatal = "Fatal",
}

export enum MaidataSubdirMode {
  None = "None",
  Genre = "Genre",
  Version = "Version",
}

export enum LicenseStatus {
  Pending = "Pending",
  Active = "Active",
  Inactive = "Inactive",
}

export enum HardwareAccelerationStatus {
  Pending = "Pending",
  Enabled = "Enabled",
  Disabled = "Disabled",
}

export enum BatchConvertPvDirection {
  UsmToMp4 = "UsmToMp4",
  Mp4ToUsm = "Mp4ToUsm",
}

export enum AssetType {
  Music = "Music",
  Movie = "Movie",
}

export interface AppVersionResult {
  version?: string | null;
  /** @format int32 */
  gameVersion?: number;
  license?: LicenseStatus;
  hardwareAcceleration?: HardwareAccelerationStatus;
  h264Encoder?: string | null;
  locale?: string | null;
  platform?: string | null;
  export?: boolean;
  standaloneMode?: boolean;
  standaloneOptPath?: string | null;
}

export interface AquaMaiConfigBackupDto {
  fileName?: string | null;
  /** @format date-time */
  timestamp?: string;
  sectionOverrides?: Record<string, boolean>;
  entryOverrides?: Record<string, any>;
  parseError?: string | null;
}

export interface AquaMaiConfigBackupPageDto {
  items?: AquaMaiConfigBackupDto[] | null;
  /** @format int32 */
  totalCount?: number;
  hasMore?: boolean;
}

export interface AquaMaiHints {
  touchPort1p?: string | null;
  touchPort2p?: string | null;
  /** @format int32 */
  touchBaudRate?: number | null;
  ledPort1p?: string | null;
  ledPort2p?: string | null;
  adxHidEnabled?: boolean | null;
  maimollerEnabled?: boolean | null;
  pdxTouchEnabled?: boolean | null;
  pdxPath1p?: string | null;
  pdxPath2p?: string | null;
  modInstalled?: boolean;
  adxDisableButtons1p?: boolean;
  adxDisableButtons2p?: boolean;
  maimollerTouch1p?: boolean;
  maimollerButton1p?: boolean;
  maimollerLed1p?: boolean;
  maimollerTouch2p?: boolean;
  maimollerButton2p?: boolean;
  maimollerLed2p?: boolean;
  disableIo4_1p?: boolean;
  disableIo4_2p?: boolean;
  singlePlayerEnabled?: boolean;
}

export interface ArrayElement {
  fieldType?: string | null;
  defaultValue?: any;
  fields?: Entry[] | null;
}

export interface AudioPreviewTime {
  /** @format double */
  startTime?: number;
  /** @format double */
  endTime?: number;
}

export interface BatchSetPropsRequest {
  ids?: MusicIdAndAssetDirPair[] | null;
  /** @format int32 */
  addVersionId?: number;
  /** @format int32 */
  genreId?: number;
  removeLevels?: boolean;
  /** @format int32 */
  version?: number;
}

export interface CamouflageInfoDto {
  name?: string | null;
  artist?: string | null;
  noteDesigner?: string | null;
  hideNoteDesigner?: boolean;
  /** @format double */
  unlockScore?: number;
  hasJacket?: boolean;
  jacketPath?: string | null;
}

export interface Chart {
  path?: string | null;
  /** @format int32 */
  level?: number;
  /** @format int32 */
  levelDecimal?: number;
  /** @format int32 */
  levelId?: number;
  /** @format int32 */
  maxNotes?: number;
  enable?: boolean;
  designer?: string | null;
  problems?: string[] | null;
}

export interface CheckAquaMaiFileResult {
  isValid?: boolean;
  version?: string | null;
  signature?: VerifyResult;
  buildDate?: string | null;
}

export interface CheckConflictEntry {
  type?: AssetType;
  upperDir?: string | null;
  lowerDir?: string | null;
  fileName?: string | null;
  /** @format int32 */
  musicId?: number;
  musicName?: string | null;
}

export interface Comment {
  commentEn?: string | null;
  commentZh?: string | null;
  nameZh?: string | null;
}

export interface CompleteSetupRequest {
  export?: boolean;
  useAuth?: boolean;
  authUsername?: string | null;
  authPassword?: string | null;
  startupEnabled?: boolean;
}

export interface ConfigDto {
  sections?: Section[] | null;
  sectionStates?: Record<string, SectionState>;
  entryStates?: Record<string, EntryState>;
  configSortYaml?: string | null;
}

export interface ConfigSave {
  sectionStates?: Record<string, SectionSave>;
  entryStates?: Record<string, EntrySave>;
}

export interface DeleteAssetRequest {
  assetDir?: string | null;
  type?: AssetType;
  fileName?: string | null;
}

export interface DiscoveryResult {
  serialPorts?: SerialDeviceCandidate[] | null;
  hidDevices?: HidDeviceCandidate[] | null;
  usbDevices?: UsbDeviceCandidate[] | null;
  recommendedSetups?: RecommendedSetup[] | null;
  aquaMaiHints?: AquaMaiHints;
}

export interface DisplayContextDto {
  deviceName?: string | null;
  /** @format int32 */
  displayIndex?: number;
  /** @format int32 */
  width?: number;
  /** @format int32 */
  height?: number;
  /** @format int32 */
  refreshRateHz?: number;
  /** @format int32 */
  orientationDegrees?: number;
  isPortrait?: boolean;
  isPrimary?: boolean;
}

export interface DisplayLatencyPointDto {
  /** @format int64 */
  timestampMs?: number;
  /** @format double */
  avgMs?: number;
  /** @format double */
  p95Ms?: number;
  category?: PresentModeCategory;
}

export interface EnsureCacheResultDto {
  success?: boolean;
  version?: string | null;
  error?: string | null;
}

export interface Entry {
  path?: string | null;
  name?: string | null;
  attribute?: EntryAttribute;
  fieldType?: string | null;
  arrayElement?: ArrayElement;
}

export interface EntryAttribute {
  comment?: Comment;
  hideWhenDefault?: boolean;
}

export interface EntrySave {
  isDefault?: boolean;
  defaultValue?: any;
  value?: any;
}

export interface EntryState {
  isDefault?: boolean;
  defaultValue?: any;
  value?: any;
}

export interface FancyEntry {
  /** @format int32 */
  id?: number;
  hasSingle?: boolean;
  hasLeft?: boolean;
  hasRight?: boolean;
  hasAudio?: boolean;
  hasCamouflage?: boolean;
  camouflageName?: string | null;
  camouflageArtist?: string | null;
  hasJacket?: boolean;
}

export interface FancyToolResult {
  success?: boolean;
  error?: string | null;
}

export interface GameModInfo {
  melonLoaderInstalled?: boolean;
  melonLoaderVersion?: string | null;
  isMelonLoaderRecommendedVersion?: boolean;
  melonLoaderProxy?: string | null;
  canRenameMelonLoaderToWinHttp?: boolean;
  aquaMaiInstalled?: boolean;
  aquaMaiVersion?: string | null;
  isJudgeDisplay4BInstalled?: boolean;
  isHidConflictExist?: boolean;
  signature?: VerifyResult;
  isAdxHidIoModAbsent?: boolean;
  isMmlLegacyLibsInstalled?: boolean;
  muModInstalled?: boolean;
  muModVersion?: string | null;
  muModChannel?: string | null;
  muModCacheVersion?: string | null;
  isBothModsPresent?: boolean;
  isFullscreenOptimizationsDisabled?: boolean;
}

export interface GenreAddRequest {
  /** @format int32 */
  id?: number;
  assetDir?: string | null;
}

export interface GenreChangeRequest {
  /** @format int32 */
  genreId?: number;
}

export interface GenreChangeResult {
  success?: boolean;
  error?: string | null;
  /** @format int32 */
  newId?: number;
}

export interface GenreEditRequest {
  name?: string | null;
  nameTwoLine?: string | null;
  /** @format int32 */
  r?: number;
  /** @format int32 */
  g?: number;
  /** @format int32 */
  b?: number;
}

export interface GenreXml {
  assetDir?: string | null;
  /** @format int32 */
  id?: number;
  filePath?: string | null;
  genreName?: string | null;
  genreNameTwoLine?: string | null;
  fileName?: string | null;
  /** @format int32 */
  colorR?: number;
  /** @format int32 */
  colorG?: number;
  /** @format int32 */
  colorB?: number;
}

export interface GetAssetDirTxtValueRequest {
  dirName?: string | null;
  fileName?: string | null;
}

export interface GetAssetsDirsResult {
  dirName?: string | null;
  subFiles?: string[] | null;
  version?: string | null;
}

export interface HardwareBridgeStatusDto {
  available?: boolean;
  platform?: string | null;
}

export interface HardwareSlotStatusDto {
  connected?: boolean;
  warning?: boolean;
  source?: string | null;
  portOrId?: string | null;
  deviceName?: string | null;
  vidPid?: string | null;
  warningCode?: string | null;
}

export interface HidCollectionInfo {
  /** @format int32 */
  usagePage?: number;
  /** @format int32 */
  usage?: number;
}

export interface HidDeviceCandidate {
  id?: string | null;
  /** @format int32 */
  vendorId?: number;
  /** @format int32 */
  productId?: number;
  productName?: string | null;
  deviceKind?: string | null;
  playerSide?: string | null;
  collections?: HidCollectionInfo[] | null;
  recommendationReason?: string | null;
}

export interface ImportChartCheckResult {
  accept?: boolean;
  errors?: ImportChartMessage[] | null;
  chartPaddings?: {
    /** @format float */
    Legacy?: number;
    /** @format float */
    Bar?: number;
    /** @format float */
    NoShift?: number;
  } | null;
  isDx?: boolean;
  title?: string | null;
  /** @format float */
  first?: number;
  previewTime?: SetAudioPreviewRequest;
  maidataLevels?: number[] | null;
}

export interface ImportChartMessage {
  message?: string | null;
  level?: MessageLevel;
}

export interface ImportChartResult {
  errors?: ImportChartMessage[] | null;
  fatal?: boolean;
}

export interface ImportDirEntry {
  name?: string | null;
  path?: string | null;
  isDirectory?: boolean;
}

export interface InstallAquaMaiOnlineDto {
  urls?: string[] | null;
  type?: string | null;
  sign?: string | null;
}

export interface InstallMmlLibsDto {
  useLegacy?: boolean;
}

export interface IntroMovieInfo {
  hasSingle?: boolean;
  hasLeft?: boolean;
  hasRight?: boolean;
  hasAudio?: boolean;
  singlePath?: string | null;
  leftPath?: string | null;
  rightPath?: string | null;
}

export interface MuModConfigDto {
  channel?: string | null;
  cachePath?: string | null;
}

export interface MusicIdAndAssetDirPair {
  /** @format int32 */
  id?: number;
  assetDir?: string | null;
}

export interface MusicXmlWithABJacket {
  filePath?: string | null;
  /** @format int32 */
  id?: number;
  /** @format int32 */
  nonDxId?: number;
  modified?: boolean;
  name?: string | null;
  sortName?: string | null;
  /** @format int32 */
  genreId?: number;
  /** @format int32 */
  addVersionId?: number;
  artist?: string | null;
  utageKanji?: string | null;
  comment?: string | null;
  /** @format int32 */
  utagePlayStyle?: number;
  /** @format int32 */
  version?: number;
  /** @format float */
  bpm?: number;
  /** @format int32 */
  subLockType?: number;
  disable?: boolean;
  longMusic?: boolean;
  shiftMethod?: string | null;
  /** @format int32 */
  utageBaseId?: number | null;
  charts?: Chart[] | null;
  assetBundleJacket?: string | null;
  pseudoAssetBundleJacket?: string | null;
  assetDir?: string | null;
  hasJacket?: boolean;
  realJacketPath?: string | null;
  isAcbAwbExist?: boolean;
  /** @format int32 */
  cueId?: number;
  /** @format int32 */
  movieId?: number;
  problems?: string[] | null;
}

export interface OpenExternalUrlRequest {
  url?: string | null;
}

export interface PdxDriverStatusDto {
  isUsingWinusb?: boolean;
  /** @format int32 */
  deviceCount?: number;
  available?: boolean;
  devicePaths?: string[] | null;
}

export interface PlayerHardwareStatusDto {
  connected?: boolean;
  merged?: boolean;
  mergedSource?: string | null;
  mergedDeviceName?: string | null;
  mergedVidPid?: string | null;
  button?: HardwareSlotStatusDto;
  touch?: HardwareSlotStatusDto;
  led?: HardwareSlotStatusDto;
  warningCodes?: string[] | null;
}

export interface PresentModeStatsDto {
  mode?: string | null;
  category?: PresentModeCategory;
  /** @format double */
  durationSeconds?: number;
  /** @format double */
  percentage?: number;
  /** @format int64 */
  frameCount?: number;
  /** @format double */
  avgDisplayLatencyMs?: number | null;
}

export interface PresentMonitorEventDto {
  /** @format int64 */
  id?: number;
  /** @format int64 */
  timestampMs?: number;
  kind?: PresentMonitorEventKind;
  level?: PresentMonitorEventLevel;
  code?: string | null;
  params?: Record<string, string>;
}

export interface PresentMonitorSnapshotDto {
  available?: boolean;
  /** @format int32 */
  osBuild?: number | null;
  running?: boolean;
  starting?: boolean;
  state?: PresentMonitorState;
  sinmaiRunning?: boolean;
  /** @format int32 */
  sinmaiPid?: number | null;
  sinmaiForeground?: boolean;
  currentPresentMode?: string | null;
  currentCategory?: PresentModeCategory;
  presentRuntime?: string | null;
  allowsTearing?: boolean | null;
  /** @format double */
  currentFps?: number | null;
  /** @format double */
  avgFrameTimeMs?: number | null;
  /** @format double */
  avgDisplayLatencyMs?: number | null;
  /** @format double */
  p95DisplayLatencyMs?: number | null;
  latencyHistory?: DisplayLatencyPointDto[] | null;
  /** @format double */
  foregroundTotalSeconds?: number;
  /** @format double */
  foregroundDirectRatio?: number;
  foregroundModeStats?: PresentModeStatsDto[] | null;
  window?: WindowContextDto;
  recentEvents?: PresentMonitorEventDto[] | null;
  lastError?: string | null;
}

export interface PresentMonitorStartResultDto {
  started?: boolean;
  alreadyRunning?: boolean;
  cancelled?: boolean;
  error?: string | null;
}

export interface PutAssetDirTxtValueRequest {
  dirName?: string | null;
  fileName?: string | null;
  content?: string | null;
}

export interface RecommendedSetup {
  mode?: string | null;
  confidence?: string | null;
  reason?: string | null;
  autoConnect?: boolean;
  playerSide?: string | null;
  touchSerialId?: string | null;
  /** @format int32 */
  touchBaudRate?: number | null;
  ledSerialId?: string | null;
  hidDeviceId?: string | null;
  usbDeviceId?: string | null;
}

export interface RequestCopyToRequest {
  music?: MusicIdAndAssetDirPair[] | null;
  removeEvents?: boolean;
  legacyFormat?: boolean;
}

export interface RequestExportMaidataRequest {
  music?: MusicIdAndAssetDirPair[] | null;
  ignoreVideo?: boolean;
  subdir?: MaidataSubdirMode;
  byId?: boolean;
}

export interface RequestPurchaseResult {
  errorMessage?: string | null;
  status?: StorePurchaseStatus;
}

export interface ResourceDirectoryFileCount {
  name?: string | null;
  /** @format int64 */
  fileCount?: number;
}

export interface ResourceJunctionItem {
  name?: string | null;
  source?: string | null;
  target?: string | null;
  status?: ResourceJunctionStatus;
  detail?: string | null;
}

export interface ResourceJunctionOverview {
  sourceRoot?: string | null;
  targetRoot?: string | null;
  selectionMode?: ResourceSourceSelectionMode;
  fileCounts?: ResourceDirectoryFileCount[] | null;
  /** @format int64 */
  totalFileCount?: number;
  detail?: string | null;
  items?: ResourceJunctionItem[] | null;
}

export interface Section {
  path?: string | null;
  entries?: Entry[] | null;
  attribute?: SectionAttribute;
}

export interface SectionAttribute {
  comment?: Comment;
  exampleHidden?: boolean;
  defaultOn?: boolean;
  alwaysEnabled?: boolean;
}

export interface SectionSave {
  isDefault?: boolean;
  defaultEnabled?: boolean;
  enabled?: boolean;
}

export interface SectionState {
  isDefault?: boolean;
  defaultEnabled?: boolean;
  enabled?: boolean;
}

export interface SerialDeviceCandidate {
  id?: string | null;
  portName?: string | null;
  friendlyName?: string | null;
  /** @format int32 */
  vendorId?: number | null;
  /** @format int32 */
  productId?: number | null;
  location?: string | null;
  recommendedFor?: string[] | null;
  recommendationReason?: string | null;
}

export interface SerialProbeResult {
  detected?: string | null;
  detail?: string | null;
}

export interface SetAudioPreviewRequest {
  /** @format double */
  startTime?: number;
  /** @format double */
  endTime?: number;
}

export interface SetChannelDto {
  channel?: string | null;
}

export interface SetDisableFullscreenOptimizationsDto {
  disabled?: boolean;
}

export interface SettingsDto {
  movieCodec?: MovieCodec;
  yuv420p?: boolean;
  noScale?: boolean;
  ignoreLevel?: boolean;
  disableBga?: boolean;
  enablePreviewMovie?: boolean;
  convertJacketToAssetBundle?: boolean;
  /** @format int32 */
  uiZoom?: number;
  /** @format double */
  targetDpiScale?: number;
}

export interface SystemStatusDto {
  sinmaiRunning?: boolean;
  /** @format int32 */
  sinmaiPid?: number | null;
  sinmaiPathMatchesCurrent?: boolean | null;
  gamePath?: string | null;
  hardwareAvailable?: boolean;
  player1?: PlayerHardwareStatusDto;
  player2?: PlayerHardwareStatusDto;
}

export interface UploadAssetDirResult {
  dirName?: string | null;
}

export interface UsbDeviceCandidate {
  id?: string | null;
  /** @format int32 */
  vendorId?: number;
  /** @format int32 */
  productId?: number;
  productName?: string | null;
  /** @format int32 */
  interfaceNumber?: number;
  deviceKind?: string | null;
  playerSide?: string | null;
  location?: string | null;
  serialNumber?: string | null;
  recommendationReason?: string | null;
}

export interface VerifyResult {
  status?: VerifyStatus;
  keyId?: PubKeyId;
}

export interface VersionXml {
  assetDir?: string | null;
  /** @format int32 */
  id?: number;
  filePath?: string | null;
  genreName?: string | null;
  genreNameTwoLine?: string | null;
  fileName?: string | null;
  /** @format int32 */
  colorR?: number;
  /** @format int32 */
  colorG?: number;
  /** @format int32 */
  colorB?: number;
  /** @format int32 */
  version?: number;
}

export interface WindowContextDto {
  isForeground?: boolean;
  windowMode?: string | null;
  /** @format int32 */
  width?: number;
  /** @format int32 */
  height?: number;
  foregroundProcessName?: string | null;
  display?: DisplayContextDto;
}

export type QueryParamsType = Record<string | number, any>;
export type ResponseFormat = keyof Omit<Body, "body" | "bodyUsed">;

export interface FullRequestParams extends Omit<RequestInit, "body"> {
  /** set parameter to `true` for call `securityWorker` for this request */
  secure?: boolean;
  /** request path */
  path: string;
  /** content type of request body */
  type?: ContentType;
  /** query params */
  query?: QueryParamsType;
  /** format of response (i.e. response.json() -> format: "json") */
  format?: ResponseFormat;
  /** request body */
  body?: unknown;
  /** base url */
  baseUrl?: string;
  /** request cancellation token */
  cancelToken?: CancelToken;
}

export type RequestParams = Omit<
  FullRequestParams,
  "body" | "method" | "query" | "path"
>;

export interface ApiConfig<SecurityDataType = unknown> {
  baseUrl?: string;
  baseApiParams?: Omit<RequestParams, "baseUrl" | "cancelToken" | "signal">;
  securityWorker?: (
    securityData: SecurityDataType | null,
  ) => Promise<RequestParams | void> | RequestParams | void;
  customFetch?: typeof fetch;
}

export interface HttpResponse<D extends unknown, E extends unknown = unknown>
  extends Response {
  data: D;
  error: E;
}

type CancelToken = Symbol | string | number;

export enum ContentType {
  Json = "application/json",
  JsonApi = "application/vnd.api+json",
  FormData = "multipart/form-data",
  UrlEncoded = "application/x-www-form-urlencoded",
  Text = "text/plain",
}

export class HttpClient<SecurityDataType = unknown> {
  public baseUrl: string = "";
  private securityData: SecurityDataType | null = null;
  private securityWorker?: ApiConfig<SecurityDataType>["securityWorker"];
  private abortControllers = new Map<CancelToken, AbortController>();
  private customFetch = (...fetchParams: Parameters<typeof fetch>) =>
    fetch(...fetchParams);

  private baseApiParams: RequestParams = {
    credentials: "same-origin",
    headers: {},
    redirect: "follow",
    referrerPolicy: "no-referrer",
  };

  constructor(apiConfig: ApiConfig<SecurityDataType> = {}) {
    Object.assign(this, apiConfig);
  }

  public setSecurityData = (data: SecurityDataType | null) => {
    this.securityData = data;
  };

  protected encodeQueryParam(key: string, value: any) {
    const encodedKey = encodeURIComponent(key);
    return `${encodedKey}=${encodeURIComponent(typeof value === "number" ? value : `${value}`)}`;
  }

  protected addQueryParam(query: QueryParamsType, key: string) {
    return this.encodeQueryParam(key, query[key]);
  }

  protected addArrayQueryParam(query: QueryParamsType, key: string) {
    const value = query[key];
    return value.map((v: any) => this.encodeQueryParam(key, v)).join("&");
  }

  protected toQueryString(rawQuery?: QueryParamsType): string {
    const query = rawQuery || {};
    const keys = Object.keys(query).filter(
      (key) => "undefined" !== typeof query[key],
    );
    return keys
      .map((key) =>
        Array.isArray(query[key])
          ? this.addArrayQueryParam(query, key)
          : this.addQueryParam(query, key),
      )
      .join("&");
  }

  protected addQueryParams(rawQuery?: QueryParamsType): string {
    const queryString = this.toQueryString(rawQuery);
    return queryString ? `?${queryString}` : "";
  }

  private contentFormatters: Record<ContentType, (input: any) => any> = {
    [ContentType.Json]: (input: any) =>
      input !== null && (typeof input === "object" || typeof input === "string")
        ? JSON.stringify(input)
        : input,
    [ContentType.JsonApi]: (input: any) =>
      input !== null && (typeof input === "object" || typeof input === "string")
        ? JSON.stringify(input)
        : input,
    [ContentType.Text]: (input: any) =>
      input !== null && typeof input !== "string"
        ? JSON.stringify(input)
        : input,
    [ContentType.FormData]: (input: any) => {
      if (input instanceof FormData) {
        return input;
      }

      return Object.keys(input || {}).reduce((formData, key) => {
        const property = input[key];
        formData.append(
          key,
          property instanceof Blob
            ? property
            : typeof property === "object" && property !== null
              ? JSON.stringify(property)
              : `${property}`,
        );
        return formData;
      }, new FormData());
    },
    [ContentType.UrlEncoded]: (input: any) => this.toQueryString(input),
  };

  protected mergeRequestParams(
    params1: RequestParams,
    params2?: RequestParams,
  ): RequestParams {
    return {
      ...this.baseApiParams,
      ...params1,
      ...(params2 || {}),
      headers: {
        ...(this.baseApiParams.headers || {}),
        ...(params1.headers || {}),
        ...((params2 && params2.headers) || {}),
      },
    };
  }

  protected createAbortSignal = (
    cancelToken: CancelToken,
  ): AbortSignal | undefined => {
    if (this.abortControllers.has(cancelToken)) {
      const abortController = this.abortControllers.get(cancelToken);
      if (abortController) {
        return abortController.signal;
      }
      return void 0;
    }

    const abortController = new AbortController();
    this.abortControllers.set(cancelToken, abortController);
    return abortController.signal;
  };

  public abortRequest = (cancelToken: CancelToken) => {
    const abortController = this.abortControllers.get(cancelToken);

    if (abortController) {
      abortController.abort();
      this.abortControllers.delete(cancelToken);
    }
  };

  public request = async <T = any, E = any>({
    body,
    secure,
    path,
    type,
    query,
    format,
    baseUrl,
    cancelToken,
    ...params
  }: FullRequestParams): Promise<HttpResponse<T, E>> => {
    const secureParams =
      ((typeof secure === "boolean" ? secure : this.baseApiParams.secure) &&
        this.securityWorker &&
        (await this.securityWorker(this.securityData))) ||
      {};
    const requestParams = this.mergeRequestParams(params, secureParams);
    const queryString = query && this.toQueryString(query);
    const payloadFormatter = this.contentFormatters[type || ContentType.Json];
    const responseFormat = format || requestParams.format;

    return this.customFetch(
      `${baseUrl || this.baseUrl || ""}${path}${queryString ? `?${queryString}` : ""}`,
      {
        ...requestParams,
        headers: {
          ...(requestParams.headers || {}),
          ...(type && type !== ContentType.FormData
            ? { "Content-Type": type }
            : {}),
        },
        signal:
          (cancelToken
            ? this.createAbortSignal(cancelToken)
            : requestParams.signal) || null,
        body:
          typeof body === "undefined" || body === null
            ? null
            : payloadFormatter(body),
      },
    ).then(async (response) => {
      const r = response as HttpResponse<T, E>;
      r.data = null as unknown as T;
      r.error = null as unknown as E;

      const responseToParse = responseFormat ? response.clone() : response;
      const data = !responseFormat
        ? r
        : await responseToParse[responseFormat]()
            .then((data) => {
              if (r.ok) {
                r.data = data;
              } else {
                r.error = data;
              }
              return r;
            })
            .catch((e) => {
              r.error = e;
              return r;
            });

      if (cancelToken) {
        this.abortControllers.delete(cancelToken);
      }

      if (!response.ok) throw data;
      return data;
    });
  };
}

/**
 * @title MaiChartManager.GenClient
 * @version 1.0
 */
export class Api<
  SecurityDataType extends unknown,
> extends HttpClient<SecurityDataType> {
  maiChartManagerServlet = {
    /**
     * No description
     *
     * @tags AddVersion
     * @name GetAllAddVersions
     * @request GET:/MaiChartManagerServlet/GetAllAddVersionsApi
     */
    GetAllAddVersions: (params: RequestParams = {}) =>
      this.request<VersionXml[], any>({
        path: `/MaiChartManagerServlet/GetAllAddVersionsApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AddVersion
     * @name EditVersion
     * @request POST:/MaiChartManagerServlet/EditVersionApi/{id}
     */
    EditVersion: (
      id: number,
      data: GenreEditRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditVersionApi/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags AddVersion
     * @name AddVersion
     * @request POST:/MaiChartManagerServlet/AddVersionApi
     */
    AddVersion: (data: GenreAddRequest, params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/AddVersionApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AddVersion
     * @name SetVersionTitleImage
     * @request PUT:/MaiChartManagerServlet/SetVersionTitleImageApi
     */
    SetVersionTitleImage: (
      data: {
        /** @format int32 */
        id?: number;
        /** @format binary */
        image?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetVersionTitleImageApi`,
        method: "PUT",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),

    /**
     * No description
     *
     * @tags AddVersion
     * @name DeleteVersion
     * @request DELETE:/MaiChartManagerServlet/DeleteVersionApi/{id}
     */
    DeleteVersion: (id: number, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteVersionApi/${id}`,
        method: "DELETE",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AppLicense
     * @name RequestPurchase
     * @request POST:/MaiChartManagerServlet/RequestPurchaseApi
     */
    RequestPurchase: (params: RequestParams = {}) =>
      this.request<RequestPurchaseResult, any>({
        path: `/MaiChartManagerServlet/RequestPurchaseApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AppLicense
     * @name VerifyOfflineKey
     * @request POST:/MaiChartManagerServlet/VerifyOfflineKeyApi
     */
    VerifyOfflineKey: (data: string, params: RequestParams = {}) =>
      this.request<boolean, any>({
        path: `/MaiChartManagerServlet/VerifyOfflineKeyApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AppStatus
     * @name GetAppStartupErrors
     * @request GET:/MaiChartManagerServlet/GetAppStartupErrorsApi
     */
    GetAppStartupErrors: (params: RequestParams = {}) =>
      this.request<string[], any>({
        path: `/MaiChartManagerServlet/GetAppStartupErrorsApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AppStatus
     * @name GetSystemStatus
     * @request GET:/MaiChartManagerServlet/GetSystemStatusApi
     */
    GetSystemStatus: (params: RequestParams = {}) =>
      this.request<SystemStatusDto, any>({
        path: `/MaiChartManagerServlet/GetSystemStatusApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AppVersion
     * @name GetAppVersion
     * @request GET:/MaiChartManagerServlet/GetAppVersionApi
     */
    GetAppVersion: (params: RequestParams = {}) =>
      this.request<AppVersionResult, any>({
        path: `/MaiChartManagerServlet/GetAppVersionApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetBundleViewer
     * @name LaunchAssetBundleViewer
     * @request POST:/MaiChartManagerServlet/LaunchAssetBundleViewerApi
     */
    LaunchAssetBundleViewer: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/LaunchAssetBundleViewerApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name CreateAssetDir
     * @request POST:/MaiChartManagerServlet/CreateAssetDirApi
     */
    CreateAssetDir: (data: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/CreateAssetDirApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name DeleteAssetDir
     * @request DELETE:/MaiChartManagerServlet/DeleteAssetDirApi
     */
    DeleteAssetDir: (data: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteAssetDirApi`,
        method: "DELETE",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name GetAssetsDirs
     * @request GET:/MaiChartManagerServlet/GetAssetsDirsApi
     */
    GetAssetsDirs: (params: RequestParams = {}) =>
      this.request<GetAssetsDirsResult[], any>({
        path: `/MaiChartManagerServlet/GetAssetsDirsApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name GetAssetDirTxtValue
     * @request POST:/MaiChartManagerServlet/GetAssetDirTxtValueApi
     */
    GetAssetDirTxtValue: (
      data: GetAssetDirTxtValueRequest,
      params: RequestParams = {},
    ) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/GetAssetDirTxtValueApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name DeleteAssetDirTxt
     * @request DELETE:/MaiChartManagerServlet/DeleteAssetDirTxtApi
     */
    DeleteAssetDirTxt: (
      data: GetAssetDirTxtValueRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteAssetDirTxtApi`,
        method: "DELETE",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name PutAssetDirTxtValue
     * @request PUT:/MaiChartManagerServlet/PutAssetDirTxtValueApi
     */
    PutAssetDirTxtValue: (
      data: PutAssetDirTxtValueRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/PutAssetDirTxtValueApi`,
        method: "PUT",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name RequestLocalImportDir
     * @request POST:/MaiChartManagerServlet/RequestLocalImportDirApi
     */
    RequestLocalImportDir: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/RequestLocalImportDirApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AssetDir
     * @name UploadAssetDir
     * @request POST:/MaiChartManagerServlet/UploadAssetDirApi/{destName}
     */
    UploadAssetDir: (destName: string, params: RequestParams = {}) =>
      this.request<UploadAssetDirResult, any>({
        path: `/MaiChartManagerServlet/UploadAssetDirApi/${destName}`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags AudioConvertTool
     * @name AudioConvertTool
     * @request POST:/MaiChartManagerServlet/AudioConvertToolApi
     */
    AudioConvertTool: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/AudioConvertToolApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name EditChartLevel
     * @request POST:/MaiChartManagerServlet/EditChartLevelApi/{assetDir}/{id}/{level}
     */
    EditChartLevel: (
      id: number,
      level: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditChartLevelApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name EditChartLevelDisplay
     * @request POST:/MaiChartManagerServlet/EditChartLevelDisplayApi/{assetDir}/{id}/{level}
     */
    EditChartLevelDisplay: (
      id: number,
      level: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditChartLevelDisplayApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name EditChartLevelDecimal
     * @request POST:/MaiChartManagerServlet/EditChartLevelDecimalApi/{assetDir}/{id}/{level}
     */
    EditChartLevelDecimal: (
      id: number,
      level: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditChartLevelDecimalApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name EditChartDesigner
     * @request POST:/MaiChartManagerServlet/EditChartDesignerApi/{assetDir}/{id}/{level}
     */
    EditChartDesigner: (
      id: number,
      level: number,
      assetDir: string,
      data: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditChartDesignerApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name EditChartNoteCount
     * @request POST:/MaiChartManagerServlet/EditChartNoteCountApi/{assetDir}/{id}/{level}
     */
    EditChartNoteCount: (
      id: number,
      level: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditChartNoteCountApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name EditChartEnable
     * @request POST:/MaiChartManagerServlet/EditChartEnableApi/{assetDir}/{id}/{level}
     */
    EditChartEnable: (
      id: number,
      level: number,
      assetDir: string,
      data: boolean,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditChartEnableApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Chart
     * @name ReplaceChart
     * @request POST:/MaiChartManagerServlet/ReplaceChartApi/{assetDir}/{id}/{level}
     */
    ReplaceChart: (
      id: number,
      level: number,
      assetDir: string,
      data: {
        /** @format binary */
        file?: File;
        shift?: ShiftMethod;
        side?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<ImportChartResult, any>({
        path: `/MaiChartManagerServlet/ReplaceChartApi/${assetDir}/${id}/${level}`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ChartPreview
     * @name ChartPreview
     * @request GET:/MaiChartManagerServlet/ChartPreviewApi/{assetDir}/{id}/{level}
     */
    ChartPreview: (
      id: number,
      level: number,
      assetDir: string,
      query?: {
        side?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/ChartPreviewApi/${assetDir}/${id}/${level}`,
        method: "GET",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags CheckConflict
     * @name CheckConflict
     * @request POST:/MaiChartManagerServlet/CheckConflictApi
     */
    CheckConflict: (data: string, params: RequestParams = {}) =>
      this.request<CheckConflictEntry[], any>({
        path: `/MaiChartManagerServlet/CheckConflictApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags CheckConflict
     * @name DeleteAssets
     * @request DELETE:/MaiChartManagerServlet/DeleteAssetsApi
     */
    DeleteAssets: (data: DeleteAssetRequest[], params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteAssetsApi`,
        method: "DELETE",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Configuration
     * @name GetAquaMaiConfig
     * @request GET:/MaiChartManagerServlet/GetAquaMaiConfigApi
     */
    GetAquaMaiConfig: (
      query?: {
        /** @default false */
        forceDefault?: boolean;
        /** @default false */
        skipSignatureCheck?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<ConfigDto, any>({
        path: `/MaiChartManagerServlet/GetAquaMaiConfigApi`,
        method: "GET",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Configuration
     * @name GetAquaMaiConfigBackups
     * @request GET:/MaiChartManagerServlet/GetAquaMaiConfigBackupsApi
     */
    GetAquaMaiConfigBackups: (
      query?: {
        /** @default false */
        skipSignatureCheck?: boolean;
        /**
         * @format int32
         * @default 0
         */
        offset?: number;
        /**
         * @format int32
         * @default 30
         */
        limit?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<AquaMaiConfigBackupPageDto, any>({
        path: `/MaiChartManagerServlet/GetAquaMaiConfigBackupsApi`,
        method: "GET",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Configuration
     * @name SetAquaMaiConfig
     * @request PUT:/MaiChartManagerServlet/SetAquaMaiConfigApi
     */
    SetAquaMaiConfig: (data: ConfigSave, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetAquaMaiConfigApi`,
        method: "PUT",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags CueConvert
     * @name GetMusicWav
     * @request GET:/MaiChartManagerServlet/GetMusicWavApi/{id}
     */
    GetMusicWav: (id: number, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetMusicWavApi/${id}`,
        method: "GET",
        ...params,
      }),

    /**
     * No description
     *
     * @tags CueConvert
     * @name SetAudio
     * @request PUT:/MaiChartManagerServlet/SetAudioApi/{assetDir}/{id}
     */
    SetAudio: (
      id: number,
      assetDir: string,
      data: {
        /** @format float */
        padding?: number;
        /** @format binary */
        file?: File;
        /** @format binary */
        awb?: File;
        /** @format binary */
        preview?: File;
        /** @default false */
        ignoreGapless?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetAudioApi/${assetDir}/${id}`,
        method: "PUT",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),

    /**
     * No description
     *
     * @tags CueConvert
     * @name SetAudioPreview
     * @request POST:/MaiChartManagerServlet/SetAudioPreviewApi/{id}
     */
    SetAudioPreview: (
      id: number,
      data: SetAudioPreviewRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetAudioPreviewApi/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags CueConvert
     * @name GetAudioPreviewTime
     * @request GET:/MaiChartManagerServlet/GetAudioPreviewTimeApi/{id}
     */
    GetAudioPreviewTime: (id: number, params: RequestParams = {}) =>
      this.request<AudioPreviewTime, any>({
        path: `/MaiChartManagerServlet/GetAudioPreviewTimeApi/${id}`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name GetFancyList
     * @request GET:/MaiChartManagerServlet/GetFancyListApi
     */
    GetFancyList: (params: RequestParams = {}) =>
      this.request<FancyEntry[], any>({
        path: `/MaiChartManagerServlet/GetFancyListApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name GetIntroMovie
     * @request GET:/MaiChartManagerServlet/GetIntroMovieApi
     */
    GetIntroMovie: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<IntroMovieInfo, any>({
        path: `/MaiChartManagerServlet/GetIntroMovieApi`,
        method: "GET",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name GetIntroMovieFile
     * @request GET:/MaiChartManagerServlet/GetIntroMovieFileApi
     */
    GetIntroMovieFile: (
      query?: {
        /** @format int32 */
        id?: number;
        side?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetIntroMovieFileApi`,
        method: "GET",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name GetIntroAudioFile
     * @request GET:/MaiChartManagerServlet/GetIntroAudioFileApi
     */
    GetIntroAudioFile: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetIntroAudioFileApi`,
        method: "GET",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name SetIntroMovie
     * @request POST:/MaiChartManagerServlet/SetIntroMovieApi
     */
    SetIntroMovie: (
      data: {
        /** @format int32 */
        id?: number;
        side?: string;
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetIntroMovieApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name SetIntroAudio
     * @request POST:/MaiChartManagerServlet/SetIntroAudioApi
     */
    SetIntroAudio: (
      data: {
        /** @format int32 */
        id?: number;
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/SetIntroAudioApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name DeleteIntroAudio
     * @request POST:/MaiChartManagerServlet/DeleteIntroAudioApi
     */
    DeleteIntroAudio: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/DeleteIntroAudioApi`,
        method: "POST",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name DeleteIntroMovie
     * @request POST:/MaiChartManagerServlet/DeleteIntroMovieApi
     */
    DeleteIntroMovie: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/DeleteIntroMovieApi`,
        method: "POST",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name GetCamouflage
     * @request GET:/MaiChartManagerServlet/GetCamouflageApi
     */
    GetCamouflage: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<CamouflageInfoDto, any>({
        path: `/MaiChartManagerServlet/GetCamouflageApi`,
        method: "GET",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name GetCamouflageJacket
     * @request GET:/MaiChartManagerServlet/GetCamouflageJacketApi
     */
    GetCamouflageJacket: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetCamouflageJacketApi`,
        method: "GET",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name SetCamouflage
     * @request POST:/MaiChartManagerServlet/SetCamouflageApi
     */
    SetCamouflage: (
      data: {
        /** @format int32 */
        id?: number;
        name?: string;
        artist?: string;
        noteDesigner?: string;
        hideNoteDesigner?: boolean;
        /** @format double */
        unlockScore?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/SetCamouflageApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name SetCamouflageJacket
     * @request POST:/MaiChartManagerServlet/SetCamouflageJacketApi
     */
    SetCamouflageJacket: (
      data: {
        /** @format int32 */
        id?: number;
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/SetCamouflageJacketApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name DeleteCamouflageJacket
     * @request POST:/MaiChartManagerServlet/DeleteCamouflageJacketApi
     */
    DeleteCamouflageJacket: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/DeleteCamouflageJacketApi`,
        method: "POST",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags FancyTool
     * @name DeleteCamouflage
     * @request POST:/MaiChartManagerServlet/DeleteCamouflageApi
     */
    DeleteCamouflage: (
      query?: {
        /** @format int32 */
        id?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<FancyToolResult, any>({
        path: `/MaiChartManagerServlet/DeleteCamouflageApi`,
        method: "POST",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Genre
     * @name GetAllGenres
     * @request GET:/MaiChartManagerServlet/GetAllGenresApi
     */
    GetAllGenres: (params: RequestParams = {}) =>
      this.request<GenreXml[], any>({
        path: `/MaiChartManagerServlet/GetAllGenresApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Genre
     * @name EditGenre
     * @request POST:/MaiChartManagerServlet/EditGenreApi/{id}
     */
    EditGenre: (
      id: number,
      data: GenreEditRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditGenreApi/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Genre
     * @name AddGenre
     * @request POST:/MaiChartManagerServlet/AddGenreApi
     */
    AddGenre: (data: GenreAddRequest, params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/AddGenreApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Genre
     * @name SetGenreTitleImage
     * @request PUT:/MaiChartManagerServlet/SetGenreTitleImageApi
     */
    SetGenreTitleImage: (
      data: {
        /** @format int32 */
        id?: number;
        /** @format binary */
        image?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetGenreTitleImageApi`,
        method: "PUT",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Genre
     * @name DeleteGenre
     * @request DELETE:/MaiChartManagerServlet/DeleteGenreApi/{id}
     */
    DeleteGenre: (id: number, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteGenreApi/${id}`,
        method: "DELETE",
        ...params,
      }),

    /**
     * No description
     *
     * @tags HardwareBridge
     * @name HardwareBridgeStatus
     * @request GET:/MaiChartManagerServlet/HardwareBridgeStatusApi
     */
    HardwareBridgeStatus: (params: RequestParams = {}) =>
      this.request<HardwareBridgeStatusDto, any>({
        path: `/MaiChartManagerServlet/HardwareBridgeStatusApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags HardwareBridge
     * @name HardwareBridgeDiscover
     * @request GET:/MaiChartManagerServlet/HardwareBridgeDiscoverApi
     */
    HardwareBridgeDiscover: (params: RequestParams = {}) =>
      this.request<DiscoveryResult, any>({
        path: `/MaiChartManagerServlet/HardwareBridgeDiscoverApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags HardwareBridge
     * @name HardwareBridgeProbeSerial
     * @request POST:/MaiChartManagerServlet/HardwareBridgeProbeSerialApi
     */
    HardwareBridgeProbeSerial: (
      query?: {
        portName?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<SerialProbeResult, any>({
        path: `/MaiChartManagerServlet/HardwareBridgeProbeSerialApi`,
        method: "POST",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ImageToAbTool
     * @name ImageToAbTool
     * @request POST:/MaiChartManagerServlet/ImageToAbToolApi
     */
    ImageToAbTool: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ImageToAbToolApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ImportBrowse
     * @name PickImportFolder
     * @request GET:/MaiChartManagerServlet/PickImportFolderApi
     */
    PickImportFolder: (params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/PickImportFolderApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ImportBrowse
     * @name ListImportDir
     * @request GET:/MaiChartManagerServlet/ListImportDirApi
     */
    ListImportDir: (
      query?: {
        path?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<ImportDirEntry[], any>({
        path: `/MaiChartManagerServlet/ListImportDirApi`,
        method: "GET",
        query: query,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ImportBrowse
     * @name ReadImportFile
     * @request GET:/MaiChartManagerServlet/ReadImportFileApi
     */
    ReadImportFile: (
      query?: {
        path?: string;
        name?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ReadImportFileApi`,
        method: "GET",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags ImportChart
     * @name ImportChartCheck
     * @request POST:/MaiChartManagerServlet/ImportChartCheckApi
     */
    ImportChartCheck: (
      data: {
        /** @format binary */
        file?: File;
        /** @default false */
        isReplacement?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<ImportChartCheckResult, any>({
        path: `/MaiChartManagerServlet/ImportChartCheckApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ImportChart
     * @name ImportChart
     * @request POST:/MaiChartManagerServlet/ImportChartApi
     */
    ImportChart: (
      data: {
        /** @format int32 */
        id?: number;
        /** @format binary */
        file?: File;
        ignoreLevelNum?: boolean;
        /** @format int32 */
        addVersionId?: number;
        /** @format int32 */
        genreId?: number;
        /** @format int32 */
        version?: number;
        assetDir?: string;
        shift?: ShiftMethod;
        /** @default false */
        utageDoublePlayer?: boolean;
        /** @format int32 */
        utageBasicLevel?: number;
        /** @format int32 */
        utageLeftLevel?: number;
        /** @format int32 */
        utageRightLevel?: number;
        /** @default false */
        debug?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<ImportChartResult, any>({
        path: `/MaiChartManagerServlet/ImportChartApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name IsMelonInstalled
     * @request GET:/MaiChartManagerServlet/IsMelonInstalledApi
     */
    IsMelonInstalled: (params: RequestParams = {}) =>
      this.request<boolean, any>({
        path: `/MaiChartManagerServlet/IsMelonInstalledApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name IsAquaMaiInstalled
     * @request GET:/MaiChartManagerServlet/IsAquaMaiInstalledApi
     */
    IsAquaMaiInstalled: (params: RequestParams = {}) =>
      this.request<boolean, any>({
        path: `/MaiChartManagerServlet/IsAquaMaiInstalledApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name GetGameModInfo
     * @request GET:/MaiChartManagerServlet/GetGameModInfoApi
     */
    GetGameModInfo: (params: RequestParams = {}) =>
      this.request<GameModInfo, any>({
        path: `/MaiChartManagerServlet/GetGameModInfoApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name SetDisableFullscreenOptimizations
     * @request POST:/MaiChartManagerServlet/SetDisableFullscreenOptimizationsApi
     */
    SetDisableFullscreenOptimizations: (
      data: SetDisableFullscreenOptimizationsDto,
      params: RequestParams = {},
    ) =>
      this.request<boolean, any>({
        path: `/MaiChartManagerServlet/SetDisableFullscreenOptimizationsApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name DeleteHidConflict
     * @request POST:/MaiChartManagerServlet/DeleteHidConflictApi
     */
    DeleteHidConflict: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteHidConflictApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name InstallMmlLibs
     * @request POST:/MaiChartManagerServlet/InstallMmlLibsApi
     */
    InstallMmlLibs: (data: InstallMmlLibsDto, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InstallMmlLibsApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name InstallJudgeDisplay4B
     * @request POST:/MaiChartManagerServlet/InstallJudgeDisplay4BApi
     */
    InstallJudgeDisplay4B: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InstallJudgeDisplay4BApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name InstallMelonLoader
     * @request POST:/MaiChartManagerServlet/InstallMelonLoaderApi
     */
    InstallMelonLoader: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InstallMelonLoaderApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name ReinstallMelonLoader
     * @request POST:/MaiChartManagerServlet/ReinstallMelonLoaderApi
     */
    ReinstallMelonLoader: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ReinstallMelonLoaderApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name RenameMelonLoaderToWinHttp
     * @request POST:/MaiChartManagerServlet/RenameMelonLoaderToWinHttpApi
     */
    RenameMelonLoaderToWinHttp: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/RenameMelonLoaderToWinHttpApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name OpenJudgeAccuracyInfoPdf
     * @request POST:/MaiChartManagerServlet/OpenJudgeAccuracyInfoPdfApi
     */
    OpenJudgeAccuracyInfoPdf: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/OpenJudgeAccuracyInfoPdfApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name InstallAquaMaiOnline
     * @request POST:/MaiChartManagerServlet/InstallAquaMaiOnlineApi
     */
    InstallAquaMaiOnline: (
      data: InstallAquaMaiOnlineDto,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InstallAquaMaiOnlineApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name InstallMuMod
     * @request POST:/MaiChartManagerServlet/InstallMuModApi
     */
    InstallMuMod: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InstallMuModApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name DeleteAquaMai
     * @request POST:/MaiChartManagerServlet/DeleteAquaMaiApi
     */
    DeleteAquaMai: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteAquaMaiApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name DeleteMuMod
     * @request POST:/MaiChartManagerServlet/DeleteMuModApi
     */
    DeleteMuMod: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteMuModApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Installation
     * @name KillGameProcess
     * @request POST:/MaiChartManagerServlet/KillGameProcessApi
     */
    KillGameProcess: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/KillGameProcessApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags LocalAssets
     * @name GetLocalAsset
     * @request GET:/MaiChartManagerServlet/GetLocalAssetApi/{fileName}
     */
    GetLocalAsset: (fileName: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetLocalAssetApi/${fileName}`,
        method: "GET",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Locale
     * @name GetCurrentLocale
     * @request GET:/MaiChartManagerServlet/GetCurrentLocaleApi
     */
    GetCurrentLocale: (params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/GetCurrentLocaleApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Locale
     * @name SetLocale
     * @request POST:/MaiChartManagerServlet/SetLocaleApi
     */
    SetLocale: (data: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetLocaleApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags ManualInstall
     * @name CheckAquaMaiFile
     * @request POST:/MaiChartManagerServlet/CheckAquaMaiFileApi
     */
    CheckAquaMaiFile: (
      data: {
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<CheckAquaMaiFileResult, any>({
        path: `/MaiChartManagerServlet/CheckAquaMaiFileApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ManualInstall
     * @name InstallAquaMaiFile
     * @request POST:/MaiChartManagerServlet/InstallAquaMaiFileApi
     */
    InstallAquaMaiFile: (
      data: {
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InstallAquaMaiFileApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MovieConvert
     * @name GetPreviewMovie
     * @request GET:/MaiChartManagerServlet/GetPreviewMovieApi/{id}
     */
    GetPreviewMovie: (id: number, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetPreviewMovieApi/${id}`,
        method: "GET",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MovieConvert
     * @name GetPreviewMovie2
     * @request HEAD:/MaiChartManagerServlet/GetPreviewMovieApi/{id}
     * @originalName GetPreviewMovie
     * @duplicate
     */
    GetPreviewMovie2: (id: number, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetPreviewMovieApi/${id}`,
        method: "HEAD",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MovieConvert
     * @name SetMovie
     * @request PUT:/MaiChartManagerServlet/SetMovieApi/{assetDir}/{id}
     */
    SetMovie: (
      id: number,
      assetDir: string,
      data: {
        /** @format double */
        padding?: number;
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetMovieApi/${assetDir}/${id}`,
        method: "PUT",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MuMod
     * @name GetMuModConfig
     * @request GET:/MaiChartManagerServlet/GetMuModConfigApi
     */
    GetMuModConfig: (params: RequestParams = {}) =>
      this.request<MuModConfigDto, any>({
        path: `/MaiChartManagerServlet/GetMuModConfigApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MuMod
     * @name SetMuModChannelAndEnsureCache
     * @request PUT:/MaiChartManagerServlet/SetMuModChannelAndEnsureCacheApi
     */
    SetMuModChannelAndEnsureCache: (
      data: SetChannelDto,
      params: RequestParams = {},
    ) =>
      this.request<EnsureCacheResultDto, any>({
        path: `/MaiChartManagerServlet/SetMuModChannelAndEnsureCacheApi`,
        method: "PUT",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MuMod
     * @name EnsureMuModCache
     * @request POST:/MaiChartManagerServlet/EnsureMuModCacheApi
     */
    EnsureMuModCache: (params: RequestParams = {}) =>
      this.request<EnsureCacheResultDto, any>({
        path: `/MaiChartManagerServlet/EnsureMuModCacheApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name GetMusicDetail
     * @request GET:/MaiChartManagerServlet/GetMusicDetailApi/{assetDir}/{id}
     */
    GetMusicDetail: (
      id: number,
      assetDir: string,
      params: RequestParams = {},
    ) =>
      this.request<MusicXmlWithABJacket, any>({
        path: `/MaiChartManagerServlet/GetMusicDetailApi/${assetDir}/${id}`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicName
     * @request POST:/MaiChartManagerServlet/EditMusicNameApi/{assetDir}/{id}
     */
    EditMusicName: (
      id: number,
      assetDir: string,
      data: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicNameApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicSortName
     * @request POST:/MaiChartManagerServlet/EditMusicSortNameApi/{assetDir}/{id}
     */
    EditMusicSortName: (
      id: number,
      assetDir: string,
      data: string,
      params: RequestParams = {},
    ) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/EditMusicSortNameApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicArtist
     * @request POST:/MaiChartManagerServlet/EditMusicArtistApi/{assetDir}/{id}
     */
    EditMusicArtist: (
      id: number,
      assetDir: string,
      data: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicArtistApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicUtageKanji
     * @request POST:/MaiChartManagerServlet/EditMusicUtageKanjiApi/{assetDir}/{id}
     */
    EditMusicUtageKanji: (
      id: number,
      assetDir: string,
      data: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicUtageKanjiApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicComment
     * @request POST:/MaiChartManagerServlet/EditMusicCommentApi/{assetDir}/{id}
     */
    EditMusicComment: (
      id: number,
      assetDir: string,
      data: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicCommentApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicBpm
     * @request POST:/MaiChartManagerServlet/EditMusicBpmApi/{assetDir}/{id}
     */
    EditMusicBpm: (
      id: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicBpmApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicVersion
     * @request POST:/MaiChartManagerServlet/EditMusicVersionApi/{assetDir}/{id}
     */
    EditMusicVersion: (
      id: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicVersionApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicGenre
     * @request POST:/MaiChartManagerServlet/EditMusicGenreApi/{assetDir}/{id}
     */
    EditMusicGenre: (
      id: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicGenreApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicAddVersion
     * @request POST:/MaiChartManagerServlet/EditMusicAddVersionApi/{assetDir}/{id}
     */
    EditMusicAddVersion: (
      id: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicAddVersionApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name EditMusicLong
     * @request POST:/MaiChartManagerServlet/EditMusicLongApi/{assetDir}/{id}
     */
    EditMusicLong: (
      id: number,
      assetDir: string,
      data: boolean,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/EditMusicLongApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name SaveMusic
     * @request POST:/MaiChartManagerServlet/SaveMusicApi/{assetDir}/{id}
     */
    SaveMusic: (id: number, assetDir: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SaveMusicApi/${assetDir}/${id}`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name DeleteMusic
     * @request DELETE:/MaiChartManagerServlet/DeleteMusicApi/{assetDir}/{id}
     */
    DeleteMusic: (id: number, assetDir: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteMusicApi/${assetDir}/${id}`,
        method: "DELETE",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name AddMusic
     * @request POST:/MaiChartManagerServlet/AddMusicApi/{assetDir}/{id}
     */
    AddMusic: (id: number, assetDir: string, params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/AddMusicApi/${assetDir}/${id}`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name SetMusicJacket
     * @request PUT:/MaiChartManagerServlet/SetMusicJacketApi/{assetDir}/{id}
     */
    SetMusicJacket: (
      id: number,
      assetDir: string,
      data: {
        /** @format binary */
        file?: File;
      },
      params: RequestParams = {},
    ) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/SetMusicJacketApi/${assetDir}/${id}`,
        method: "PUT",
        body: data,
        type: ContentType.FormData,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name GetJacket
     * @request GET:/MaiChartManagerServlet/GetJacketApi/{assetDir}/{id}
     */
    GetJacket: (id: number, assetDir: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GetJacketApi/${assetDir}/${id}`,
        method: "GET",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name RequestOpenExplorer
     * @request POST:/MaiChartManagerServlet/RequestOpenExplorerApi/{assetDir}/{id}
     */
    RequestOpenExplorer: (
      id: number,
      assetDir: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/RequestOpenExplorerApi/${assetDir}/${id}`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Music
     * @name RequestOpenXml
     * @request POST:/MaiChartManagerServlet/RequestOpenXmlApi/{assetDir}/{id}
     */
    RequestOpenXml: (
      id: number,
      assetDir: string,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/RequestOpenXmlApi/${assetDir}/${id}`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicBatch
     * @name BatchSetProps
     * @request POST:/MaiChartManagerServlet/BatchSetPropsApi
     */
    BatchSetProps: (data: BatchSetPropsRequest, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/BatchSetPropsApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicBatch
     * @name BatchDeleteMusic
     * @request DELETE:/MaiChartManagerServlet/BatchDeleteMusicApi
     */
    BatchDeleteMusic: (
      data: MusicIdAndAssetDirPair[],
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/BatchDeleteMusicApi`,
        method: "DELETE",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicList
     * @name GetMusicList
     * @request GET:/MaiChartManagerServlet/GetMusicListApi
     */
    GetMusicList: (params: RequestParams = {}) =>
      this.request<MusicXmlWithABJacket[], any>({
        path: `/MaiChartManagerServlet/GetMusicListApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicList
     * @name ReloadAll
     * @request POST:/MaiChartManagerServlet/ReloadAllApi
     */
    ReloadAll: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ReloadAllApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicTransfer
     * @name RequestCopyTo
     * @request POST:/MaiChartManagerServlet/RequestCopyToApi
     */
    RequestCopyTo: (data: RequestCopyToRequest, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/RequestCopyToApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicTransfer
     * @name ExportOpt
     * @request GET:/MaiChartManagerServlet/ExportOptApi/{assetDir}/{id}
     */
    ExportOpt: (
      id: number,
      assetDir: string,
      query?: {
        /** @default false */
        removeEvents?: boolean;
        /** @default false */
        legacyFormat?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ExportOptApi/${assetDir}/${id}`,
        method: "GET",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicTransfer
     * @name ModifyId
     * @request POST:/MaiChartManagerServlet/ModifyIdApi/{assetDir}/{id}
     */
    ModifyId: (
      id: number,
      assetDir: string,
      data: number,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ModifyIdApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicTransfer
     * @name ChangeMusicGenre
     * @request POST:/MaiChartManagerServlet/ChangeMusicGenreApi/{assetDir}/{id}
     */
    ChangeMusicGenre: (
      id: number,
      assetDir: string,
      data: GenreChangeRequest,
      params: RequestParams = {},
    ) =>
      this.request<GenreChangeResult, any>({
        path: `/MaiChartManagerServlet/ChangeMusicGenreApi/${assetDir}/${id}`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicTransfer
     * @name ExportAsMaidata
     * @request GET:/MaiChartManagerServlet/ExportAsMaidataApi/{assetDir}/{id}
     */
    ExportAsMaidata: (
      id: number,
      assetDir: string,
      query?: {
        /** @default false */
        ignoreVideo?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ExportAsMaidataApi/${assetDir}/${id}`,
        method: "GET",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags MusicTransfer
     * @name RequestExportMaidata
     * @request POST:/MaiChartManagerServlet/RequestExportMaidataApi
     */
    RequestExportMaidata: (
      data: RequestExportMaidataRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/RequestExportMaidataApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name GetGamePath
     * @request GET:/MaiChartManagerServlet/GetGamePathApi
     */
    GetGamePath: (params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/GetGamePathApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name SetGamePath
     * @request POST:/MaiChartManagerServlet/SetGamePathApi
     */
    SetGamePath: (
      data: string,
      query?: {
        /** @default false */
        save?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetGamePathApi`,
        method: "POST",
        query: query,
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name SetStandaloneOptPath
     * @request POST:/MaiChartManagerServlet/SetStandaloneOptPathApi
     */
    SetStandaloneOptPath: (
      data: string,
      query?: {
        /** @default false */
        save?: boolean;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetStandaloneOptPathApi`,
        method: "POST",
        query: query,
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name GetOptPathHistory
     * @request GET:/MaiChartManagerServlet/GetOptPathHistoryApi
     */
    GetOptPathHistory: (params: RequestParams = {}) =>
      this.request<string[], any>({
        path: `/MaiChartManagerServlet/GetOptPathHistoryApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name DeleteOptPathHistory
     * @request POST:/MaiChartManagerServlet/DeleteOptPathHistoryApi
     */
    DeleteOptPathHistory: (data: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteOptPathHistoryApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name GetGamePathHistory
     * @request GET:/MaiChartManagerServlet/GetGamePathHistoryApi
     */
    GetGamePathHistory: (params: RequestParams = {}) =>
      this.request<string[], any>({
        path: `/MaiChartManagerServlet/GetGamePathHistoryApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name DeleteGamePathHistory
     * @request POST:/MaiChartManagerServlet/DeleteGamePathHistoryApi
     */
    DeleteGamePathHistory: (data: string, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/DeleteGamePathHistoryApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name InitializeGameData
     * @request POST:/MaiChartManagerServlet/InitializeGameDataApi
     */
    InitializeGameData: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/InitializeGameDataApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name OpenFolderDialog
     * @request GET:/MaiChartManagerServlet/OpenFolderDialogApi
     */
    OpenFolderDialog: (params: RequestParams = {}) =>
      this.request<string, any>({
        path: `/MaiChartManagerServlet/OpenFolderDialogApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name GetLanAddresses
     * @request GET:/MaiChartManagerServlet/GetLanAddressesApi
     */
    GetLanAddresses: (params: RequestParams = {}) =>
      this.request<string[], any>({
        path: `/MaiChartManagerServlet/GetLanAddressesApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name CompleteSetup
     * @request POST:/MaiChartManagerServlet/CompleteSetupApi
     */
    CompleteSetup: (data: CompleteSetupRequest, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/CompleteSetupApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name CompleteStandaloneSetup
     * @request POST:/MaiChartManagerServlet/CompleteStandaloneSetupApi
     */
    CompleteStandaloneSetup: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/CompleteStandaloneSetupApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name OpenMainUi
     * @request POST:/MaiChartManagerServlet/OpenMainUIApi
     */
    OpenMainUI: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/OpenMainUIApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Oobe
     * @name SwitchToSetMode
     * @request POST:/MaiChartManagerServlet/SwitchToSetModeApi
     */
    SwitchToSetMode: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SwitchToSetModeApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Pdx
     * @name GetPdxDevicePaths
     * @request GET:/MaiChartManagerServlet/GetPdxDevicePathsApi
     */
    GetPdxDevicePaths: (params: RequestParams = {}) =>
      this.request<string[], any>({
        path: `/MaiChartManagerServlet/GetPdxDevicePathsApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Pdx
     * @name GetPdxDriverStatus
     * @request GET:/MaiChartManagerServlet/GetPdxDriverStatusApi
     */
    GetPdxDriverStatus: (params: RequestParams = {}) =>
      this.request<PdxDriverStatusDto, any>({
        path: `/MaiChartManagerServlet/GetPdxDriverStatusApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Pdx
     * @name SwitchPdxDriver
     * @request POST:/MaiChartManagerServlet/SwitchPdxDriverApi
     */
    SwitchPdxDriver: (
      query?: {
        direction?: string;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SwitchPdxDriverApi`,
        method: "POST",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags PresentMonitor
     * @name GetPresentMonitorStatus
     * @request GET:/MaiChartManagerServlet/GetPresentMonitorStatusApi
     */
    GetPresentMonitorStatus: (params: RequestParams = {}) =>
      this.request<PresentMonitorSnapshotDto, any>({
        path: `/MaiChartManagerServlet/GetPresentMonitorStatusApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags PresentMonitor
     * @name StartPresentMonitor
     * @request POST:/MaiChartManagerServlet/StartPresentMonitorApi
     */
    StartPresentMonitor: (params: RequestParams = {}) =>
      this.request<PresentMonitorStartResultDto, any>({
        path: `/MaiChartManagerServlet/StartPresentMonitorApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags PresentMonitor
     * @name StopPresentMonitor
     * @request POST:/MaiChartManagerServlet/StopPresentMonitorApi
     */
    StopPresentMonitor: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/StopPresentMonitorApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags PresentMonitor
     * @name ClearPresentMonitorEvents
     * @request POST:/MaiChartManagerServlet/ClearPresentMonitorEventsApi
     */
    ClearPresentMonitorEvents: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/ClearPresentMonitorEventsApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags PresentMonitor
     * @name PresentMonitorEvents
     * @request GET:/MaiChartManagerServlet/PresentMonitorEventsApi
     */
    PresentMonitorEvents: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/PresentMonitorEventsApi`,
        method: "GET",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ResourceJunction
     * @name GetResourceJunctionStatus
     * @request GET:/MaiChartManagerServlet/GetResourceJunctionStatusApi
     */
    GetResourceJunctionStatus: (params: RequestParams = {}) =>
      this.request<ResourceJunctionOverview, any>({
        path: `/MaiChartManagerServlet/GetResourceJunctionStatusApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ResourceJunction
     * @name AutoSelectResourceJunctionSource
     * @request POST:/MaiChartManagerServlet/AutoSelectResourceJunctionSourceApi
     */
    AutoSelectResourceJunctionSource: (params: RequestParams = {}) =>
      this.request<ResourceJunctionOverview, any>({
        path: `/MaiChartManagerServlet/AutoSelectResourceJunctionSourceApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ResourceJunction
     * @name SelectResourceJunctionSource
     * @request POST:/MaiChartManagerServlet/SelectResourceJunctionSourceApi
     */
    SelectResourceJunctionSource: (params: RequestParams = {}) =>
      this.request<ResourceJunctionOverview, any>({
        path: `/MaiChartManagerServlet/SelectResourceJunctionSourceApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ResourceJunction
     * @name SelectResourceJunctionTarget
     * @request POST:/MaiChartManagerServlet/SelectResourceJunctionTargetApi
     */
    SelectResourceJunctionTarget: (params: RequestParams = {}) =>
      this.request<ResourceJunctionOverview, any>({
        path: `/MaiChartManagerServlet/SelectResourceJunctionTargetApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ResourceJunction
     * @name CreateResourceJunctions
     * @request POST:/MaiChartManagerServlet/CreateResourceJunctionsApi
     */
    CreateResourceJunctions: (params: RequestParams = {}) =>
      this.request<ResourceJunctionOverview, any>({
        path: `/MaiChartManagerServlet/CreateResourceJunctionsApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags ResourceJunction
     * @name RemoveResourceJunctions
     * @request POST:/MaiChartManagerServlet/RemoveResourceJunctionsApi
     */
    RemoveResourceJunctions: (params: RequestParams = {}) =>
      this.request<ResourceJunctionOverview, any>({
        path: `/MaiChartManagerServlet/RemoveResourceJunctionsApi`,
        method: "POST",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Settings
     * @name GetSettings
     * @request GET:/MaiChartManagerServlet/GetSettingsApi
     */
    GetSettings: (params: RequestParams = {}) =>
      this.request<SettingsDto, any>({
        path: `/MaiChartManagerServlet/GetSettingsApi`,
        method: "GET",
        format: "json",
        ...params,
      }),

    /**
     * No description
     *
     * @tags Settings
     * @name SetSettings
     * @request PUT:/MaiChartManagerServlet/SetSettingsApi
     */
    SetSettings: (data: SettingsDto, params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/SetSettingsApi`,
        method: "PUT",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Shell
     * @name OpenExternalUrl
     * @request POST:/MaiChartManagerServlet/OpenExternalUrlApi
     */
    OpenExternalUrl: (
      data: OpenExternalUrlRequest,
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/OpenExternalUrlApi`,
        method: "POST",
        body: data,
        type: ContentType.Json,
        ...params,
      }),

    /**
     * No description
     *
     * @tags Shell
     * @name OpenStandaloneOptFolder
     * @request POST:/MaiChartManagerServlet/OpenStandaloneOptFolderApi
     */
    OpenStandaloneOptFolder: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/OpenStandaloneOptFolderApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags VideoConvertTool
     * @name VideoConvertTool
     * @request POST:/MaiChartManagerServlet/VideoConvertToolApi
     */
    VideoConvertTool: (params: RequestParams = {}) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/VideoConvertToolApi`,
        method: "POST",
        ...params,
      }),

    /**
     * No description
     *
     * @tags VideoConvertTool
     * @name BatchConvertPvTool
     * @request POST:/MaiChartManagerServlet/BatchConvertPvToolApi
     */
    BatchConvertPvTool: (
      query?: {
        folderPath?: string;
        direction?: BatchConvertPvDirection;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/BatchConvertPvToolApi`,
        method: "POST",
        query: query,
        ...params,
      }),

    /**
     * No description
     *
     * @tags VrcProcess
     * @name GenAllMusicPreviewMp3ForVrc
     * @request POST:/MaiChartManagerServlet/GenAllMusicPreviewMp3ForVrcApi
     */
    GenAllMusicPreviewMp3ForVrc: (
      data: {
        targetDir?: string;
        /** @format int32 */
        maxConcurrency?: number;
      },
      params: RequestParams = {},
    ) =>
      this.request<void, any>({
        path: `/MaiChartManagerServlet/GenAllMusicPreviewMp3ForVrcApi`,
        method: "POST",
        body: data,
        type: ContentType.FormData,
        ...params,
      }),
  };
}
