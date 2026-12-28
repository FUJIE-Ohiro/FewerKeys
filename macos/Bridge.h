#pragma once
#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>
// transcribe.cpp v0.6.0 public ABI. Defaults are initialized by the library.
const char *transcribe_version(void);
size_t transcribe_abi_struct_size(int);
int transcribe_init_backends_default(void);
int transcribe_open(const char *, const void *, const void *, void **);
void transcribe_session_free(void *);
void transcribe_run_params_init(void *);
int transcribe_run(void *, const float *, int, const void *);
bool transcribe_was_truncated(void *);
const char *transcribe_full_text(void *);
