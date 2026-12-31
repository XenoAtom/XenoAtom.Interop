# Lists the crates that are compiled into AccessKit for the targets in $TARGETS, and into the standard library of Rust.
# The standard input is the source of AccessKit (tar). The standard output is a tar with:
#   crates.txt, std-crates.txt    target|name and version|license|repository
#   crates/<name>-<version>/      the license files of a crate, or .cargo_vcs_info.json if it has none
#   std/                          the notices of the standard library itself
set -eu
exec 3>&1 >&2

rustup component add rust-src

list() { # file package...
    file=$1; shift
    for target in $TARGETS; do
        # Not the macros: they run in the compiler, and nothing of them is in the library
        cargo tree --locked --target "$target" "$@" -e normal,no-proc-macro --prefix none --no-dedupe -f '{p}|{l}|{r}' > /tmp/tree
        sort -u /tmp/tree | sed "s/^/$target|/" >> "/out/$file"
    done
    cargo vendor --locked --versioned-dirs "/vendor/$file" > /dev/null
}

mkdir -p /source /vendor /out/crates /out/std
tar x -C /source
cd /source
list crates.txt

library=$(rustc --print sysroot)/lib/rustlib/src/rust/library
cd "$library"
# With the features of the library that Rust ships
RUSTC_BOOTSTRAP=1 list std-crates.txt -p std --features backtrace,panic-unwind

for folder in /vendor/*/*; do
    to=/out/crates/$(basename "$folder")
    mkdir -p "$to"
    find "$folder" -maxdepth 1 -type f \( -iname 'license*' -o -iname 'licence*' -o -iname 'copying*' -o -iname 'copyright*' -o -iname 'notice*' -o -iname 'unlicense*' \) -exec cp {} "$to" \;
    if [ -z "$(ls "$to")" ] && [ -f "$folder/.cargo_vcs_info.json" ]; then cp "$folder/.cargo_vcs_info.json" "$to"; fi
done

documents=$(rustc --print sysroot)/share/doc/rust
cp "$documents/COPYRIGHT-library.html" /out/std
cp "$documents/licenses/Unicode-3.0.txt" "$documents/licenses/Apache-2.0.txt" /out/std
cp compiler-builtins/LICENSE.txt /out/std/compiler-builtins.txt
cp compiler-builtins/libm/LICENSE.txt /out/std/libm.txt
for part in backtrace stdarch portable-simd; do cp $part/LICENSE-MIT /out/std/$part.txt; done

tar c -C /out . >&3
