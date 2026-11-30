// Resolved only by the isolated fixture server; no real backend, telemetry or user library.
import {ref} from 'vue';
export const locale=ref('zh');
export const getUrl=suffix=>new URL('/mock/'+suffix,location.origin).href;
