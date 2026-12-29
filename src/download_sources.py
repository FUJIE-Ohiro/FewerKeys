"""Alternate locations for the exact weights shipped in the public catalog."""

# The hosts use different commit IDs. Match an entire release, never a
# hostname substitution, a moving branch or a user-supplied endpoint.
# The installer must still verify the complete file before using it.
_PAIRS = (
    ('unsloth/Qwen3-4B-Instruct-2507-GGUF', 'Qwen3-4B-Instruct-2507-Q4_K_M.gguf',
     'a06e946bb6b655725eafa393f4a9745d460374c9', '4fe83b58251456d9551801897e48aa47fe6087ef',
     '3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597', 2497281120),
    ('lmstudio-community/Qwen2.5-7B-Instruct-GGUF', 'Qwen2.5-7B-Instruct-Q4_K_M.gguf',
     'a8bb3906b78b3009770d7ae7d116be2ea892802d', '91089ed0511450749ec839dd2b156dd2dcbba634',
     '3e357ab3eda2c442f25c0080bb8998eedc05fd16ce1728eacff9ccc5c3d240c6', 4683073952),
    ('lmstudio-community/Qwen3-14B-GGUF', 'Qwen3-14B-Q4_K_M.gguf',
     '0e50c01ee999871cc2b0021a02bbd9ee3379507a', '007efb674463d8ca7e9115026c5b53b73abf2709',
     '712c0791d5124d3dd6d1e4968de1201207afeae49c6e10fbeb9c58fe00c58555', 9001753376),
)

_ALTERNATES = {
    (f'https://huggingface.co/{repo}/resolve/{hf_rev}/{filename}', sha, length):
        f'https://modelscope.cn/models/{repo}/resolve/{ms_rev}/{filename}'
    for repo, filename, hf_rev, ms_rev, sha, length in _PAIRS
}


def mirrors(url: str, digest: str, size: int) -> list[str]:
    alternate = _ALTERNATES.get((url, digest, size))
    return [alternate] if alternate else []
