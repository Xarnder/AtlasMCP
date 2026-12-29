#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/attr.h>
#include <sys/file.h>
#include <sys/mount.h>
#include <sys/stat.h>
#include <sys/xattr.h>
#include <unistd.h>
#include <uuid/uuid.h>
int probe(const char *p, long long *a) {
  struct stat s;
  if (fstatat(AT_FDCWD, p, &s, AT_SYMLINK_NOFOLLOW_ANY))
    return 0;
  a[0] = s.st_dev;
  a[1] = s.st_ino;
  a[2] = s.st_size;
  a[3] = s.st_mtimespec.tv_sec;
  a[4] = s.st_mtimespec.tv_nsec;
  a[5] = s.st_ctimespec.tv_sec;
  a[6] = s.st_ctimespec.tv_nsec;
  a[7] = s.st_nlink;
  a[8] = s.st_flags;
  a[9] = s.st_uid;
  a[10] = s.st_gen;
  if (s.st_flags & SF_DATALESS)
    return 3;
  return S_ISDIR(s.st_mode) ? 2 : S_ISREG(s.st_mode) ? 1 : 0;
}
int localdisk(const char *p) {
  struct statfs v;
  return !statfs(p, &v) && (v.f_flags & MNT_LOCAL) &&
         !strcmp(v.f_fstypename, "apfs");
}
int safeopen(const char *p) {
  long long a[11];
  if (probe(p, a) != 1 || !localdisk(p))
    return -1;
  return open(p, O_RDONLY | O_NOFOLLOW_ANY | O_NONBLOCK | O_CLOEXEC);
}
int fingerprint(const char *p, const char *home, char *out) {
  long long a[11], b[11], h[11];
  char parent[4096], actual[4096];
  if (strlen(p) >= sizeof(parent))
    return 0;
  strcpy(parent, p);
  char *sep = strrchr(parent, '/');
  if (!sep)
    return 0;
  *sep = 0;
  if (probe(home, h) != 2 || probe(parent, b) != 2 || probe(p, a) != 1 ||
      !realpath(p, actual) || strcmp(actual, p) || a[0] != b[0] ||
      a[0] != h[0] || a[7] != 1 || a[9] != getuid() || b[9] != getuid() ||
      !localdisk(p) ||
      a[8] & (UF_IMMUTABLE | UF_APPEND | SF_IMMUTABLE | SF_APPEND | UF_HIDDEN |
              UF_COMPRESSED) ||
      access(parent, W_OK) || access(p, W_OK))
    return 0;
  char attrs[8192];
  ssize_t n = listxattr(p, attrs, sizeof(attrs), XATTR_NOFOLLOW);
  if (n < 0)
    return 0;
  for (int i = 0; i < n; i += strlen(attrs + i) + 1)
    if (strcasestr(attrs + i, "cloud") || strcasestr(attrs + i, "provider") ||
        strcasestr(attrs + i, "resourcefork"))
      return 0;
  struct attrlist request = {.bitmapcount = ATTR_BIT_MAP_COUNT,
                             .volattr = ATTR_VOL_INFO | ATTR_VOL_UUID};
  struct {
    uint32_t len;
    uuid_t uuid;
  } volume = {0};
  uuid_string_t name;
  if (getattrlist(parent, &request, &volume, sizeof(volume), FSOPT_NOFOLLOW) ||
      volume.len != sizeof(volume) || uuid_is_null(volume.uuid))
    return 0;
  uuid_unparse(volume.uuid, name);
  snprintf(
      out, 512,
      "%s-%lld-%lld-%lld-%lld-%lld-%lld-%lld-%lld-%lld-%lld-%lld-%lld-%lld",
      name, h[1], b[1], b[10], a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[8],
      a[9], a[10]);
  return 1;
}
#include <libproc.h>
#include <sys/proc_info.h>
int idlefile(const char *p) {
  pid_t ids[128];
  int n = proc_listpidspath(
      PROC_ALL_PIDS, 0, p, PROC_LISTPIDSPATH_EXCLUDE_EVTONLY, ids, sizeof(ids));
  if (n < 0 || n >= sizeof(ids))
    return 0;
  for (int i = 0; i < n / sizeof(pid_t); i++)
    if (ids[i] != getpid())
      return 0;
  return 1;
}
int parentok(void) {
  char path[PROC_PIDPATHINFO_MAXSIZE], self[PROC_PIDPATHINFO_MAXSIZE];
  if (proc_pidpath(getppid(), path, sizeof(path)) <= 0 ||
      proc_pidpath(getpid(), self, sizeof(self)) <= 0)
    return 0;
  char *name = strstr(self, "/Atlas Review.app/Contents/MacOS/AtlasReview");
  if (!name)
    return 0;
  *name = 0;
  return !strncmp(path, self, strlen(self)) &&
         !strcmp(path + strlen(self), "/atlas-mcp");
}
#include <regex.h>
int cachekind(const char *path, const char *home) {
  size_t len = strlen(home);
  if (strncmp(path, home, len) || strncmp(path + len, "/Library/Caches/", 16))
    return 0;
  const char *relative = path + len + 16;
  if (strncmp(relative, "Google/Chrome/", 14) &&
      strncmp(relative, "pip/http-v2/", 12))
    return 0;
  const char *pattern[] = {"^Google/Chrome/(Default|Profile "
                           "[0-9]+)/Cache/Cache_Data/[0-9a-f]{16}_[01]$",
                           "^pip/http-v2/[0-9a-f]/[0-9a-f]/[0-9a-f]/[0-9a-f]/"
                           "[0-9a-f]/[0-9a-f]{56}\\.body$"};
  for (int i = 0; i < 2; i++) {
    regex_t expr;
    if (regcomp(&expr, pattern[i], REG_EXTENDED | REG_NOSUB))
      return 0;
    int match = !regexec(&expr, relative, 0, NULL, 0);
    regfree(&expr);
    if (!match)
      continue;
    char witness[4096];
    if (strlen(path) >= sizeof(witness))
      return 0;
    strcpy(witness, path);
    if (i == 0)
      strcpy(strrchr(witness, '/') + 1, "index");
    else {
      witness[strlen(witness) - 5] = 0;
      char *name = strrchr(witness, '/') + 1;
      for (int j = 0; j < 5; j++)
        if (name[j] != name[j * 2 - 10])
          return 0;
    }
    long long a[11], b[11];
    if (probe(witness, b) != 1 || probe(path, a) != 1 || b[9] != getuid() ||
        b[0] != a[0] || a[7] != 1 || a[2] <= 0)
      return 0;
    return i + 1;
  }
  return 0;
}
