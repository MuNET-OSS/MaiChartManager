#ifndef AB_MACOS_THUMBNAILER_H
#define AB_MACOS_THUMBNAILER_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct AbThumbnailBuffer {
    uint32_t width;
    uint32_t height;
    bool is_alpha8;
    uint8_t *data;
    size_t len;
} AbThumbnailBuffer;

bool ab_thumbnail_from_path(const char *path_utf8, uint32_t max_size, AbThumbnailBuffer *out);
void ab_thumbnail_free(AbThumbnailBuffer buf);

#ifdef __cplusplus
}
#endif

#endif /* AB_MACOS_THUMBNAILER_H */
