// DiskMap core: multithreaded full-volume scanner + incremental live tree (Windows, std-only).
//
// FFI entry points are consumed by the C# CLI / WinUI 3 front-end.
// Scan semantics match fastscan.rs: FindFirstFileExW(FIND_EX_INFO_BASIC + LARGE_FETCH),
// reparse points skipped, sparse/compressed files sized via GetCompressedFileSizeW,
// cluster-rounded allocation, zero-byte files count one cluster.
//
// Live updates: every node (directories and files) is appended to a shared discovery-order
// tree as soon as its parent directory is scanned. The front-end polls dm_live_poll() at its
// display refresh rate and receives only nodes added since the previous poll. Final result
// is rebuilt from the same tree into a DFS preorder sorted by disk usage.

use std::collections::VecDeque;
use std::ffi::c_void;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, Instant};

#[repr(C)]
struct Win32FindDataW {
    attributes: u32,
    creation_time: [u32; 2],
    last_access_time: [u32; 2],
    last_write_time: [u32; 2],
    size_high: u32,
    size_low: u32,
    reserved0: u32,
    reserved1: u32,
    file_name: [u16; 260],
    alt_file_name: [u16; 14],
}

type Handle = *mut c_void;

extern "system" {
    fn FindFirstFileExW(
        lp_file_name: *const u16,
        info_level: u32,
        find_data: *mut Win32FindDataW,
        search_op: u32,
        search_filter: *mut c_void,
        flags: u32,
    ) -> Handle;
    fn FindNextFileW(h_find: Handle, find_data: *mut Win32FindDataW) -> i32;
    fn FindClose(h_find: Handle) -> i32;
    fn GetCompressedFileSizeW(file_name: *const u16, size_high: *mut u32) -> u32;
    fn GetDiskFreeSpaceW(
        root: *const u16,
        sectors_per_cluster: *mut u32,
        bytes_per_sector: *mut u32,
        free_clusters: *mut u32,
        total_clusters: *mut u32,
    ) -> i32;
    fn WideCharToMultiByte(
        code_page: u32,
        flags: u32,
        wide: *const u16,
        wide_len: i32,
        out: *mut u8,
        out_len: i32,
        default_char: *const u8,
        used_default: *mut i32,
    ) -> i32;
    fn MultiByteToWideChar(
        code_page: u32,
        flags: u32,
        mb: *const u8,
        mb_len: i32,
        out: *mut u16,
        out_len: i32,
    ) -> i32;
}

const CP_UTF8: u32 = 65001;
const INVALID_HANDLE: Handle = -1isize as Handle;
const ATTR_DIRECTORY: u32 = 0x10;
const ATTR_SPARSE: u32 = 0x200;
const ATTR_REPARSE: u32 = 0x400;
const ATTR_COMPRESSED: u32 = 0x800;

const FIND_EX_INFO_BASIC: u32 = 1;
const FIND_FIRST_EX_LARGE_FETCH: u32 = 2;

const STATE_RUNNING: u32 = 0;
const STATE_DONE: u32 = 1;
const STATE_CANCELLED: u32 = 2;
const STATE_ERROR: u32 = 3;

const FLAG_DIR: u32 = 1;
const FLAG_ROOT: u32 = 2;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct DmNode {
    pub path_offset: u64,
    pub path_len: u32,
    pub flags: u32,
    pub parent: i32,
    pub first_child: i32,
    pub next_sibling: i32,
    pub depth: u16,
    pub attributes: u16,
    pub size: u64,
    pub disk: u64,
    pub file_count: u64,
    pub dir_count: u64,
    pub created: u64,
    pub modified: u64,
    pub accessed: u64,
}

#[repr(C)]
pub struct DmProgress {
    pub dirs: u64,
    pub files: u64,
    pub logical: u64,
    pub disk: u64,
    pub errors: u64,
    pub elapsed_ms: f64,
    pub state: u32,
    pub error_code: u32,
}

#[repr(C)]
pub struct DmResult {
    pub nodes_ptr: *const DmNode,
    pub node_count: u64,
    pub paths_ptr: *const u8,
    pub paths_len: u64,
    pub root_index: i32,
    pub total_dirs: u64,
    pub total_files: u64,
    pub total_logical: u64,
    pub total_disk: u64,
    pub cluster_size: u64,
    pub scan_ms: f64,
    pub build_ms: f64,
}

#[repr(C)]
pub struct DmDelta {
    pub nodes_ptr: *const DmNode,
    pub node_count: u64,
    pub paths_ptr: *const u8,
    pub paths_len: u64,
    pub total_nodes: u64,
}

// Chunked storage: appends never reallocate/copy existing data, so the scanner never holds
// the live lock during a large memcpy (which used to stall the UI poll for hundreds of ms).
const NODE_CHUNK: usize = 1 << 15; // 32768 nodes (~2 MB)
const PATH_CHUNK: usize = 1 << 22; // 4 MB of path bytes
const STEAL_CHUNK: usize = 16;

#[derive(Default)]
struct LiveState {
    node_chunks: Vec<Vec<DmNode>>,
    node_len: usize,
    path_chunks: Vec<Vec<u8>>,
    path_len: usize,
}

impl LiveState {
    fn node_count(&self) -> usize {
        self.node_len
    }

    fn path_len(&self) -> usize {
        self.path_len
    }

    fn push_node(&mut self, n: DmNode) -> u32 {
        let idx = self.node_len;
        if self.node_chunks.last().map_or(true, |c| c.len() >= NODE_CHUNK) {
            self.node_chunks.push(Vec::with_capacity(NODE_CHUNK));
        }
        self.node_chunks.last_mut().unwrap().push(n);
        self.node_len += 1;
        idx as u32
    }

    fn push_path(&mut self, bytes: &[u8]) -> u64 {
        let start = self.path_len;
        let mut rest = bytes;
        while !rest.is_empty() {
            if self.path_chunks.last().map_or(true, |c| c.len() >= PATH_CHUNK) {
                self.path_chunks.push(Vec::with_capacity(PATH_CHUNK));
            }
            let chunk = self.path_chunks.last_mut().unwrap();
            let room = PATH_CHUNK - chunk.len();
            let take = room.min(rest.len());
            chunk.extend_from_slice(&rest[..take]);
            rest = &rest[take..];
        }
        self.path_len += bytes.len();
        start as u64
    }

    // Bulk append of one directory's arena paths; returns the starting path offset.
    fn push_paths_bulk(&mut self, bytes: &[u8]) -> u64 {
        let start = self.path_len;
        let mut rest = bytes;
        while !rest.is_empty() {
            if self.path_chunks.last().map_or(true, |c| c.len() >= PATH_CHUNK) {
                self.path_chunks.push(Vec::with_capacity(PATH_CHUNK));
            }
            let chunk = self.path_chunks.last_mut().unwrap();
            let room = PATH_CHUNK - chunk.len();
            let take = room.min(rest.len());
            chunk.extend_from_slice(&rest[..take]);
            rest = &rest[take..];
        }
        self.path_len += bytes.len();
        start as u64
    }

    // Bulk append of one directory's nodes; returns the starting node index.
    fn push_nodes_bulk(&mut self, nodes: &[DmNode]) -> u32 {
        let idx = self.node_len;
        let mut rest = nodes;
        while !rest.is_empty() {
            if self.node_chunks.last().map_or(true, |c| c.len() >= NODE_CHUNK) {
                self.node_chunks.push(Vec::with_capacity(NODE_CHUNK));
            }
            let chunk = self.node_chunks.last_mut().unwrap();
            let room = NODE_CHUNK - chunk.len();
            let take = room.min(rest.len());
            chunk.extend_from_slice(&rest[..take]);
            rest = &rest[take..];
        }
        self.node_len += nodes.len();
        idx as u32
    }

    fn node(&self, i: usize) -> &DmNode {
        &self.node_chunks[i / NODE_CHUNK][i % NODE_CHUNK]
    }

    fn copy_nodes_from(&self, start: usize, out: &mut Vec<DmNode>) {
        let mut i = start;
        while i < self.node_len {
            let chunk = &self.node_chunks[i / NODE_CHUNK];
            let off = i % NODE_CHUNK;
            let end = (off + (self.node_len - i)).min(chunk.len());
            out.extend_from_slice(&chunk[off..end]);
            i += end - off;
        }
    }

    fn copy_paths_from(&self, start: usize, out: &mut Vec<u8>) {
        let mut i = start;
        while i < self.path_len {
            let chunk = &self.path_chunks[i / PATH_CHUNK];
            let off = i % PATH_CHUNK;
            let end = (off + (self.path_len - i)).min(chunk.len());
            out.extend_from_slice(&chunk[off..end]);
            i += end - off;
        }
    }

    fn copy_path_to(&self, offset: usize, len: usize, out: &mut Vec<u8>) {
        let end_abs = offset + len;
        let mut i = offset;
        while i < end_abs {
            let chunk = &self.path_chunks[i / PATH_CHUNK];
            let off = i % PATH_CHUNK;
            let end = (off + (end_abs - i)).min(chunk.len());
            out.extend_from_slice(&chunk[off..end]);
            i += end - off;
        }
    }

    fn cmp_paths(&self, a_off: usize, a_len: usize, b_off: usize, b_len: usize) -> std::cmp::Ordering {
        let n = a_len.min(b_len);
        let mut k = 0usize;
        while k < n {
            let ca = &self.path_chunks[(a_off + k) / PATH_CHUNK][(a_off + k) % PATH_CHUNK..];
            let cb = &self.path_chunks[(b_off + k) / PATH_CHUNK][(b_off + k) % PATH_CHUNK..];
            let take = ca.len().min(cb.len()).min(n - k);
            match ca[..take].cmp(&cb[..take]) {
                std::cmp::Ordering::Equal => k += take,
                ord => return ord,
            }
        }
        a_len.cmp(&b_len)
    }
}

struct Job {
    path: Vec<u8>,
    node: u32,
    depth: u16,
}

struct ScanShared {
    queues: Vec<Mutex<VecDeque<Job>>>,
    pending: AtomicUsize,
    cancelled: AtomicBool,
    live: Mutex<LiveState>,
    dirs: AtomicU64,
    files: AtomicU64,
    logical: AtomicU64,
    disk: AtomicU64,
    errors: AtomicU64,
}

struct FastEntry {
    path_off: u32,
    path_len: u32,
    is_dir: bool,
    size: u64,
    disk: u64,
    attributes: u16,
    created: u64,
    modified: u64,
    accessed: u64,
}

const FILETIME_UNIX_EPOCH_SECS: u64 = 11_644_473_600;

fn filetime_to_unix(ft: u64) -> u64 {
    (ft / 10_000_000).saturating_sub(FILETIME_UNIX_EPOCH_SECS)
}

fn find_time_to_unix(t: &[u32; 2]) -> u64 {
    let raw = (t[0] as u64) | ((t[1] as u64) << 32);
    filetime_to_unix(raw)
}

fn system_time_to_unix(t: std::io::Result<std::time::SystemTime>) -> u64 {
    t.ok()
        .and_then(|t| t.duration_since(std::time::UNIX_EPOCH).ok())
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

#[derive(Clone, Copy, Default)]
struct DirTotals {
    dirs: u64,
    files: u64,
    logical: u64,
    disk: u64,
}

struct ScanOutput {
    nodes: Vec<DmNode>,
    paths: Vec<u8>,
}

struct DmHandle {
    shared: Arc<ScanShared>,
    state: AtomicU32,
    error_code: AtomicU32,
    started: Instant,
    scan_ns: AtomicU64,
    build_ns: AtomicU64,
    cluster: u64,
    output: Mutex<Option<ScanOutput>>,
    delta_nodes: Mutex<Vec<DmNode>>,
    delta_paths: Mutex<Vec<u8>>,
    stats: Mutex<(u64, u64, u64, u64)>,
}

fn to_wide(s: &str) -> Vec<u16> {
    let mut v: Vec<u16> = s.encode_utf16().collect();
    v.push(0);
    v
}

fn normalize_root(input: &str) -> String {
    let mut s = input.trim().replace('/', "\\");
    while s.len() > 3 && s.ends_with('\\') {
        s.pop();
    }
    if s.len() == 2 && s.as_bytes()[1] == b':' {
        s.push('\\');
    }
    s
}

fn cluster_size(root: &str) -> u64 {
    let w = to_wide(root);
    let (mut spc, mut bps, mut free, mut total) = (0u32, 0u32, 0u32, 0u32);
    unsafe {
        if GetDiskFreeSpaceW(w.as_ptr(), &mut spc, &mut bps, &mut free, &mut total) != 0 {
            let c = spc as u64 * bps as u64;
            if c > 0 {
                return c;
            }
        }
    }
    4096
}

fn compressed_size_wide(target: &[u16]) -> u64 {
    let prefixed: Vec<u16>;
    let ptr = if target.len() >= 4
        && target[0] == b'\\' as u16
        && target[1] == b'\\' as u16
        && target[2] == b'?' as u16
        && target[3] == b'\\' as u16
    {
        target.as_ptr()
    } else {
        let mut v = Vec::with_capacity(target.len() + 5);
        v.extend_from_slice(&[b'\\' as u16, b'\\' as u16, b'?' as u16, b'\\' as u16]);
        v.extend_from_slice(target);
        if v.last() != Some(&0) {
            v.push(0);
        }
        prefixed = v;
        prefixed.as_ptr()
    };
    let mut high = 0u32;
    let low = unsafe { GetCompressedFileSizeW(ptr, &mut high) };
    if low == 0xFFFF_FFFF {
        let err = std::io::Error::last_os_error().raw_os_error().unwrap_or(0);
        if err != 0 {
            return u64::MAX;
        }
    }
    ((high as u64) << 32) | low as u64
}

fn utf16_to_utf8_append(src: &[u16], scratch: &mut [u8], out: &mut Vec<u8>) {
    if src.is_empty() {
        return;
    }
    unsafe {
        let need = WideCharToMultiByte(
            CP_UTF8,
            0,
            src.as_ptr(),
            src.len() as i32,
            std::ptr::null_mut(),
            0,
            std::ptr::null(),
            std::ptr::null_mut(),
        );
        if need <= 0 {
            return;
        }
        if (need as usize) <= scratch.len() {
            let n = WideCharToMultiByte(
                CP_UTF8,
                0,
                src.as_ptr(),
                src.len() as i32,
                scratch.as_mut_ptr(),
                scratch.len() as i32,
                std::ptr::null(),
                std::ptr::null_mut(),
            );
            if n > 0 {
                out.extend_from_slice(&scratch[..n as usize]);
            }
        } else {
            let mut v = vec![0u8; need as usize];
            let n = WideCharToMultiByte(
                CP_UTF8,
                0,
                src.as_ptr(),
                src.len() as i32,
                v.as_mut_ptr(),
                need,
                std::ptr::null(),
                std::ptr::null_mut(),
            );
            if n > 0 {
                out.extend_from_slice(&v[..n as usize]);
            }
        }
    }
}

// Per-thread reusable scan buffers: arena holds every entry's path bytes contiguously in
// enumeration order, entries reference [path_off, path_off + path_len). All buffers are
// reused across directories, so scanning allocates nothing per file or per directory.
struct ScanScratch {
    arena: Vec<u8>,
    entries: Vec<FastEntry>,
    dir_w: Vec<u16>,
    prefix: Vec<u16>,
    pattern: Vec<u16>,
    wide_buf: Vec<u16>,
    utf8_scratch: [u8; 2048],
    totals: DirTotals,
}

impl ScanScratch {
    fn new() -> Self {
        ScanScratch {
            arena: Vec::with_capacity(64 * 96),
            entries: Vec::with_capacity(64),
            dir_w: Vec::with_capacity(512),
            prefix: Vec::with_capacity(512),
            pattern: Vec::with_capacity(520),
            wide_buf: Vec::with_capacity(520),
            utf8_scratch: [0u8; 2048],
            totals: DirTotals::default(),
        }
    }

    fn scan_dir(&mut self, dir_utf8: &[u8], cluster: u64, cancelled: &AtomicBool) {
        self.arena.clear();
        self.entries.clear();
        self.totals = DirTotals::default();

        let long_path = dir_utf8.len() + 3 > 248;
        self.dir_w.clear();
        unsafe {
            let need = MultiByteToWideChar(
                CP_UTF8,
                0,
                dir_utf8.as_ptr(),
                dir_utf8.len() as i32,
                std::ptr::null_mut(),
                0,
            );
            if need > 0 {
                let old = self.dir_w.len();
                self.dir_w.resize(old + need as usize, 0);
                let n = MultiByteToWideChar(
                    CP_UTF8,
                    0,
                    dir_utf8.as_ptr(),
                    dir_utf8.len() as i32,
                    self.dir_w.as_mut_ptr().add(old),
                    need,
                );
                self.dir_w.truncate(old + n.max(0) as usize);
            }
        }
        let trailing_sep = self.dir_w.last() == Some(&(b'\\' as u16));
        self.prefix.clear();
        self.prefix.extend_from_slice(&self.dir_w);
        if !trailing_sep {
            self.prefix.push(b'\\' as u16);
        }

        self.pattern.clear();
        if long_path {
            self.pattern.extend_from_slice(&[b'\\' as u16, b'\\' as u16, b'?' as u16, b'\\' as u16]);
        }
        self.pattern.extend_from_slice(&self.prefix);
        self.pattern.push(b'*' as u16);
        self.pattern.push(0);

        let mut data: Win32FindDataW = unsafe { std::mem::zeroed() };
        let h = unsafe {
            FindFirstFileExW(
                self.pattern.as_ptr(),
                FIND_EX_INFO_BASIC,
                &mut data,
                0,
                std::ptr::null_mut(),
                FIND_FIRST_EX_LARGE_FETCH,
            )
        };
        if h == INVALID_HANDLE {
            return;
        }

        let mut counter: u32 = 0;
        loop {
            if counter & 0x3FF == 0 && cancelled.load(Ordering::Relaxed) {
                break;
            }
            counter = counter.wrapping_add(1);
            let attrs = data.attributes;
            let name_len = data.file_name.iter().position(|&c| c == 0).unwrap_or(0);
            if name_len > 0 {
                let name_slice = &data.file_name[..name_len];
                let is_dot = name_len == 1 && name_slice[0] == b'.' as u16;
                let is_dotdot =
                    name_len == 2 && name_slice[0] == b'.' as u16 && name_slice[1] == b'.' as u16;
                if !is_dot && !is_dotdot && (attrs & ATTR_REPARSE) == 0 {
                    self.wide_buf.clear();
                    self.wide_buf.extend_from_slice(&self.prefix);
                    self.wide_buf.extend_from_slice(name_slice);
                    let path_w_len = self.wide_buf.len();
                    self.wide_buf.push(0);

                    let path_off = self.arena.len() as u32;
                    utf16_to_utf8_append(
                        &self.wide_buf[..path_w_len],
                        &mut self.utf8_scratch,
                        &mut self.arena,
                    );
                    let path_len = self.arena.len() as u32 - path_off;

                    let created = find_time_to_unix(&data.creation_time);
                    let modified = find_time_to_unix(&data.last_write_time);
                    let accessed = find_time_to_unix(&data.last_access_time);
                    let attributes = attrs as u16;
                    if attrs & ATTR_DIRECTORY != 0 {
                        self.entries.push(FastEntry {
                            path_off,
                            path_len,
                            is_dir: true,
                            size: 0,
                            disk: 0,
                            attributes,
                            created,
                            modified,
                            accessed,
                        });
                        self.totals.dirs += 1;
                    } else {
                        let size = ((data.size_high as u64) << 32) | data.size_low as u64;
                        let disk = if attrs & (ATTR_SPARSE | ATTR_COMPRESSED) != 0 {
                            let cs = compressed_size_wide(&self.wide_buf[..path_w_len + 1]);
                            if cs != u64::MAX {
                                cs
                            } else if size == 0 {
                                cluster
                            } else {
                                (size + cluster - 1) / cluster * cluster
                            }
                        } else if size == 0 {
                            cluster
                        } else {
                            (size + cluster - 1) / cluster * cluster
                        };
                        self.entries.push(FastEntry {
                            path_off,
                            path_len,
                            is_dir: false,
                            size,
                            disk,
                            attributes,
                            created,
                            modified,
                            accessed,
                        });
                        self.totals.files += 1;
                        self.totals.logical += size;
                        self.totals.disk += disk;
                    }
                }
            }
            let more = unsafe { FindNextFileW(h, &mut data) };
            if more == 0 {
                break;
            }
        }
        unsafe {
            FindClose(h);
        }
    }
}

#[cfg(windows)]
fn set_below_normal_priority() {
    #[link(name = "kernel32")]
    extern "system" {
        fn GetCurrentThread() -> *mut core::ffi::c_void;
        fn SetThreadPriority(h: *mut core::ffi::c_void, p: i32) -> i32;
    }
    // THREAD_PRIORITY_BELOW_NORMAL = -1：扫描线程让出 CPU 给 UI/定时线程，避免高负载下界面刷新被拖到数百毫秒乃至数秒
    unsafe { SetThreadPriority(GetCurrentThread(), -1); }
}

#[cfg(not(windows))]
fn set_below_normal_priority() {}

#[cfg(windows)]
fn set_thread_affinity(mask: Option<usize>) {
    let m = match mask {
        Some(m) => m,
        None => return,
    };
    #[link(name = "kernel32")]
    extern "system" {
        fn GetCurrentThread() -> *mut core::ffi::c_void;
        fn SetThreadAffinityMask(h: *mut core::ffi::c_void, mask: usize) -> usize;
    }
    unsafe { SetThreadAffinityMask(GetCurrentThread(), m); }
}

#[cfg(not(windows))]
fn set_thread_affinity(_mask: Option<usize>) {}

// 规划扫描线程数与亲和性：
// - 自动(threads==0)：使用系统最大线程数的一半（至少 1），避开 GUI 所在物理核心的全部逻辑处理器
// - 手动：使用指定线程数；只有线程数等于系统最大线程数时不避让，其余都只使用 GUI 核心以外的逻辑处理器
fn plan_scan_threads(threads: u32, gui_core_mask: u64) -> (usize, Option<usize>) {
    let max = thread::available_parallelism().map(|n| n.get()).unwrap_or(8);
    let all: usize = if max == 0 || max > 64 {
        0
    } else if max == usize::BITS as usize {
        usize::MAX
    } else {
        (1usize << max) - 1
    };
    let mut gui_mask = 0usize;
    if all != 0 && gui_core_mask != 0 {
        let m = gui_core_mask as usize;
        if m & !all == 0 {
            gui_mask = m;
        }
    }
    let avail = all & !gui_mask;
    let n_threads = if threads == 0 {
        let half = (max / 2).max(1);
        if avail != 0 { half.min(avail.count_ones() as usize) } else { half }
    } else {
        threads as usize
    }
    .clamp(1, 64);
    let affinity = if all != 0 && avail != 0 && n_threads < max { Some(avail) } else { None };
    (n_threads, affinity)
}

fn worker(sh: Arc<ScanShared>, worker_id: usize, cluster: u64, affinity: Option<usize>) {
    set_below_normal_priority();
    set_thread_affinity(affinity);
    let n = sh.queues.len();
    let mut scan = ScanScratch::new();
    let mut nodes_buf: Vec<DmNode> = Vec::with_capacity(64);
    let mut children: Vec<Job> = Vec::new();
    let mut child_idx: Vec<u32> = Vec::new();
    let mut stolen: Vec<Job> = Vec::new();
    let mut spins: u32 = 0;
    loop {
        if sh.cancelled.load(Ordering::Relaxed) {
            break;
        }
        // Own deque first: pop_back -> LIFO -> DFS locality.
        let mut job = {
            let mut own = sh.queues[worker_id].lock().unwrap();
            own.pop_back()
        };
        if job.is_none() {
            // Steal the oldest half (up to STEAL_CHUNK) from the next non-empty victim.
            for k in 1..n {
                let idx = (worker_id + k) % n;
                let mut victim = sh.queues[idx].lock().unwrap();
                let len = victim.len();
                if len > 0 {
                    let take = (len / 2).max(1).min(STEAL_CHUNK);
                    stolen.clear();
                    for _ in 0..take {
                        if let Some(j) = victim.pop_front() {
                            stolen.push(j);
                        }
                    }
                    drop(victim);
                    let mut own = sh.queues[worker_id].lock().unwrap();
                    for j in stolen.drain(..) {
                        own.push_back(j);
                    }
                    job = own.pop_back();
                    break;
                }
            }
        }
        let job = match job {
            Some(j) => {
                spins = 0;
                j
            }
            None => {
                if sh.pending.load(Ordering::Acquire) == 0 {
                    break;
                }
                spins += 1;
                if spins < 64 {
                    thread::yield_now();
                } else {
                    thread::sleep(Duration::from_micros(50));
                }
                continue;
            }
        };

        let depth = job.depth.saturating_add(1);
        scan.scan_dir(&job.path, cluster, &sh.cancelled);
        let t = scan.totals;
        sh.dirs.fetch_add(t.dirs, Ordering::Relaxed);
        sh.files.fetch_add(t.files, Ordering::Relaxed);
        sh.logical.fetch_add(t.logical, Ordering::Relaxed);
        sh.disk.fetch_add(t.disk, Ordering::Relaxed);

        if !sh.cancelled.load(Ordering::Relaxed) && !scan.entries.is_empty() {
            // Build nodes outside the live lock; path_offset temporarily holds the arena offset.
            nodes_buf.clear();
            child_idx.clear();
            children.clear();
            {
                let arena = &scan.arena;
                for (ei, e) in scan.entries.iter().enumerate() {
                    let flags = if e.is_dir { FLAG_DIR } else { 0 };
                    nodes_buf.push(DmNode {
                        path_offset: e.path_off as u64,
                        path_len: e.path_len,
                        flags,
                        parent: job.node as i32,
                        first_child: -1,
                        next_sibling: -1,
                        depth,
                        attributes: e.attributes,
                        size: e.size,
                        disk: e.disk,
                        file_count: if e.is_dir { 0 } else { 1 },
                        dir_count: 0,
                        created: e.created,
                        modified: e.modified,
                        accessed: e.accessed,
                    });
                    if e.is_dir {
                        child_idx.push(ei as u32);
                        let start = e.path_off as usize;
                        children.push(Job {
                            path: arena[start..start + e.path_len as usize].to_vec(),
                            node: 0,
                            depth,
                        });
                    }
                }
            }
            // One bulk commit per directory: paths and nodes are appended in the same order,
            // so node ids and absolute path offsets are assigned consistently.
            let base_node = {
                let mut live = sh.live.lock().unwrap();
                let base_node = live.node_count() as u32;
                let base_path = live.path_len() as u64;
                for nd in nodes_buf.iter_mut() {
                    nd.path_offset += base_path;
                }
                live.push_paths_bulk(&scan.arena);
                live.push_nodes_bulk(&nodes_buf);
                base_node
            };
            for (ci, &ei) in child_idx.iter().enumerate() {
                children[ci].node = base_node + ei;
            }
            let pushed = children.len();
            if pushed > 0 {
                sh.pending.fetch_add(pushed, Ordering::AcqRel);
            }
            {
                let mut own = sh.queues[worker_id].lock().unwrap();
                for c in children.drain(..) {
                    own.push_back(c);
                }
            }
        }
        sh.pending.fetch_sub(1, Ordering::AcqRel);
    }
}

fn build_tree(live: LiveState) -> (ScanOutput, u64, u64, u64, u64) {
    let src = live;
    let count = src.node_count();
    let mut parent: Vec<i32> = vec![-1; count];
    for i in 1..count {
        parent[i] = src.node(i).parent;
    }

    let mut total_size: Vec<u64> = vec![0; count];
    let mut total_disk: Vec<u64> = vec![0; count];
    let mut file_count: Vec<u64> = vec![0; count];
    let mut dir_count: Vec<u64> = vec![0; count];
    // Discovery order guarantees parent id < child id, so one reverse pass accumulates
    // every ancestor total in O(N) instead of walking each node's ancestor chain.
    for i in 0..count {
        let ni = src.node(i);
        if (ni.flags & FLAG_DIR) == 0 {
            total_size[i] = ni.size;
            total_disk[i] = ni.disk;
            file_count[i] = 1;
        }
    }
    for i in (1..count).rev() {
        let p = parent[i] as usize;
        let is_dir = (src.node(i).flags & FLAG_DIR) != 0;
        total_size[p] += total_size[i];
        total_disk[p] += total_disk[i];
        file_count[p] += file_count[i];
        dir_count[p] += dir_count[i] + if is_dir { 1 } else { 0 };
    }

    let mut child_total: Vec<u32> = vec![0; count];
    for i in 1..count {
        child_total[parent[i] as usize] += 1;
    }
    let mut offset: Vec<u32> = vec![0; count + 1];
    for i in 0..count {
        offset[i + 1] = offset[i] + child_total[i];
    }
    let mut kids: Vec<u32> = vec![0; count.saturating_sub(1)];
    let mut cursor: Vec<u32> = offset[..count].to_vec();
    for i in 1..count {
        let p = parent[i] as usize;
        kids[cursor[p] as usize] = i as u32;
        cursor[p] += 1;
    }
    drop(cursor);
    for p in 0..count {
        let (a, b) = (offset[p] as usize, offset[p + 1] as usize);
        if b - a > 1 {
            kids[a..b].sort_by(|&x, &y| {
                let nx = src.node(x as usize);
                let ny = src.node(y as usize);
                total_disk[y as usize]
                    .cmp(&total_disk[x as usize])
                    .then_with(|| {
                        src.cmp_paths(
                            nx.path_offset as usize,
                            nx.path_len as usize,
                            ny.path_offset as usize,
                            ny.path_len as usize,
                        )
                    })
            });
        }
    }

    let mut next_sib: Vec<i32> = vec![-1; count];
    for p in 0..count {
        let (a, b) = (offset[p] as usize, offset[p + 1] as usize);
        for j in a..b.saturating_sub(1) {
            next_sib[kids[j] as usize] = kids[j + 1] as i32;
        }
    }

    let mut order: Vec<u32> = Vec::with_capacity(count);
    let mut stack: Vec<u32> = Vec::with_capacity(256);
    stack.push(0);
    while let Some(u) = stack.pop() {
        order.push(u);
        let p = u as usize;
        let (a, b) = (offset[p] as usize, offset[p + 1] as usize);
        for j in (a..b).rev() {
            stack.push(kids[j]);
        }
    }
    let mut final_of: Vec<u32> = vec![0; count];
    for (pos, &orig) in order.iter().enumerate() {
        final_of[orig as usize] = pos as u32;
    }
    let mut depth_of: Vec<u16> = vec![0; count];
    for &orig in &order {
        let p = parent[orig as usize];
        if p >= 0 && orig != 0 {
            depth_of[orig as usize] = depth_of[p as usize].saturating_add(1);
        }
    }

    let mut nodes: Vec<DmNode> = Vec::with_capacity(count);
    let mut paths: Vec<u8> = Vec::with_capacity(src.path_len());
    for &orig in &order {
        let oi = orig as usize;
        let sn = src.node(oi);
        let path_offset = paths.len() as u64;
        src.copy_path_to(sn.path_offset as usize, sn.path_len as usize, &mut paths);
        let mut flags = sn.flags & FLAG_DIR;
        if orig == 0 {
            flags |= FLAG_ROOT;
        }
        let first_child = if child_total[oi] > 0 {
            final_of[kids[offset[oi] as usize] as usize] as i32
        } else {
            -1
        };
        let next_sibling = if next_sib[oi] >= 0 {
            final_of[next_sib[oi] as usize] as i32
        } else {
            -1
        };
        nodes.push(DmNode {
            path_offset,
            path_len: sn.path_len,
            flags,
            parent: if orig == 0 { -1 } else { final_of[parent[oi] as usize] as i32 },
            first_child,
            next_sibling,
            depth: depth_of[oi],
            attributes: sn.attributes,
            size: total_size[oi],
            disk: total_disk[oi],
            file_count: file_count[oi],
            dir_count: dir_count[oi],
            created: sn.created,
            modified: sn.modified,
            accessed: sn.accessed,
        });
    }
    let total_dirs = nodes.iter().filter(|n| n.flags & FLAG_DIR != 0).count() as u64;
    let total_files = count as u64 - total_dirs;
    let total_logical = total_size[0];
    let total_disk_all = total_disk[0];
    (ScanOutput { nodes, paths }, total_dirs, total_files, total_logical, total_disk_all)
}

fn run_scan(handle: Arc<DmHandle>, root: String, n_threads: usize, affinity: Option<usize>) {
    set_below_normal_priority();
    set_thread_affinity(affinity);
    let t0 = Instant::now();
    let shared = handle.shared.clone();
    let cluster = handle.cluster;

    {
        let mut own = shared.queues[0].lock().unwrap();
        own.push_back(Job { path: root.into_bytes(), node: 0, depth: 0 });
    }
    shared.pending.store(1, Ordering::Release);
    shared.dirs.store(1, Ordering::Relaxed);

    let mut handles = Vec::with_capacity(n_threads);
    for worker_id in 0..n_threads {
        let sh = shared.clone();
        handles.push(thread::spawn(move || worker(sh, worker_id, cluster, affinity)));
    }
    for h in handles {
        if h.join().is_err() {
            handle.shared.errors.fetch_add(1, Ordering::Relaxed);
        }
    }
    let scan_ns = t0.elapsed().as_nanos() as u64;
    handle.scan_ns.store(scan_ns, Ordering::Release);

    if shared.cancelled.load(Ordering::Relaxed) {
        handle.state.store(STATE_CANCELLED, Ordering::Release);
        return;
    }

    let tb = Instant::now();
    let live = std::mem::take(&mut *shared.live.lock().unwrap());
    let (output, dirs, files, logical, disk) = build_tree(live);
    let build_ns = tb.elapsed().as_nanos() as u64;
    handle.build_ns.store(build_ns, Ordering::Release);
    {
        let mut stats = handle.stats.lock().unwrap();
        *stats = (dirs, files, logical, disk);
    }
    {
        let mut out = handle.output.lock().unwrap();
        *out = Some(output);
    }
    handle.state.store(STATE_DONE, Ordering::Release);
}

#[no_mangle]
pub unsafe extern "C" fn dm_version() -> u32 {
    10004
}

#[no_mangle]
pub unsafe extern "C" fn dm_scan_start(
    root_ptr: *const u8,
    root_len: usize,
    threads: u32,
    gui_core_mask: u64,
) -> *mut DmHandle {
    if root_ptr.is_null() || root_len == 0 {
        return std::ptr::null_mut();
    }
    let root_slice = std::slice::from_raw_parts(root_ptr, root_len);
    let root_str = match std::str::from_utf8(root_slice) {
        Ok(s) => s,
        Err(_) => return std::ptr::null_mut(),
    };
    let root = normalize_root(root_str);
    if root.is_empty() {
        return std::ptr::null_mut();
    }
    let (n_threads, affinity) = plan_scan_threads(threads, gui_core_mask);

    let valid = std::fs::metadata(&root).map(|m| m.is_dir()).unwrap_or(false);
    let cluster = if valid { cluster_size(&root) } else { 4096 };

    let mut live = LiveState::default();
    if valid {
        let root_bytes = root.as_bytes();
        let meta = std::fs::metadata(&root);
        let (root_created, root_modified, root_accessed) = match &meta {
            Ok(m) => (
                system_time_to_unix(m.created()),
                system_time_to_unix(m.modified()),
                system_time_to_unix(m.accessed()),
            ),
            Err(_) => (0, 0, 0),
        };
        live.push_path(root_bytes);
        live.push_node(DmNode {
            path_offset: 0,
            path_len: root_bytes.len() as u32,
            flags: FLAG_DIR | FLAG_ROOT,
            parent: -1,
            first_child: -1,
            next_sibling: -1,
            depth: 0,
            attributes: ATTR_DIRECTORY as u16,
            size: 0,
            disk: 0,
            file_count: 0,
            dir_count: 0,
            created: root_created,
            modified: root_modified,
            accessed: root_accessed,
        });
    }

    let mut queues: Vec<Mutex<VecDeque<Job>>> = Vec::with_capacity(n_threads);
    for _ in 0..n_threads {
        queues.push(Mutex::new(VecDeque::new()));
    }
    let shared = Arc::new(ScanShared {
        queues,
        pending: AtomicUsize::new(0),
        cancelled: AtomicBool::new(false),
        live: Mutex::new(live),
        dirs: AtomicU64::new(0),
        files: AtomicU64::new(0),
        logical: AtomicU64::new(0),
        disk: AtomicU64::new(0),
        errors: AtomicU64::new(0),
    });
    let handle = Arc::new(DmHandle {
        shared,
        state: AtomicU32::new(if valid { STATE_RUNNING } else { STATE_ERROR }),
        error_code: AtomicU32::new(if valid { 0 } else { 1 }),
        started: Instant::now(),
        scan_ns: AtomicU64::new(0),
        build_ns: AtomicU64::new(0),
        cluster,
        output: Mutex::new(None),
        delta_nodes: Mutex::new(Vec::new()),
        delta_paths: Mutex::new(Vec::new()),
        stats: Mutex::new((0, 0, 0, 0)),
    });
    if !valid {
        return Arc::into_raw(handle) as *mut DmHandle;
    }
    let h2 = handle.clone();
    let root_clone = root;
    if thread::Builder::new()
        .name("dm-scan".into())
        .spawn(move || run_scan(h2, root_clone, n_threads, affinity))
        .is_err()
    {
        handle.state.store(STATE_ERROR, Ordering::Release);
        handle.error_code.store(2, Ordering::Release);
    }
    Arc::into_raw(handle) as *mut DmHandle
}

#[no_mangle]
pub unsafe extern "C" fn dm_progress(h: *mut DmHandle, out: *mut DmProgress) -> u32 {
    if h.is_null() || out.is_null() {
        return STATE_ERROR;
    }
    let h = &*h;
    let state = h.state.load(Ordering::Acquire);
    let elapsed_ms = h.started.elapsed().as_secs_f64() * 1000.0;
    *out = DmProgress {
        dirs: h.shared.dirs.load(Ordering::Relaxed),
        files: h.shared.files.load(Ordering::Relaxed),
        logical: h.shared.logical.load(Ordering::Relaxed),
        disk: h.shared.disk.load(Ordering::Relaxed),
        errors: h.shared.errors.load(Ordering::Relaxed),
        elapsed_ms,
        state,
        error_code: h.error_code.load(Ordering::Acquire),
    };
    state
}

/// Returns nodes appended since `since` (node count already consumed by the caller).
/// `path_offset` values are absolute offsets into the cumulative path stream; the caller
/// appends `paths_ptr[0..paths_len]` to its own path buffer, so offsets stay valid.
#[no_mangle]
pub unsafe extern "C" fn dm_live_poll(
    h: *mut DmHandle,
    since: u64,
    out: *mut DmDelta,
) -> i32 {
    if h.is_null() || out.is_null() {
        return 0;
    }
    let h = &*h;
    let live = match h.shared.live.lock() {
        Ok(g) => g,
        Err(_) => return 0,
    };
    let total = live.node_count() as u64;
    if since > total {
        return 0;
    }
    let start = since as usize;
    let new_count = total - since;
    let path_start = if start < total as usize {
        live.node(start).path_offset as usize
    } else {
        live.path_len()
    };
    let mut dn = match h.delta_nodes.lock() {
        Ok(g) => g,
        Err(_) => return 0,
    };
    let mut dp = match h.delta_paths.lock() {
        Ok(g) => g,
        Err(_) => return 0,
    };
    dn.clear();
    if new_count > 0 {
        live.copy_nodes_from(start, &mut dn);
    }
    dp.clear();
    if path_start < live.path_len() {
        live.copy_paths_from(path_start, &mut dp);
    }
    *out = DmDelta {
        nodes_ptr: dn.as_ptr(),
        node_count: new_count,
        paths_ptr: dp.as_ptr(),
        paths_len: dp.len() as u64,
        total_nodes: total,
    };
    1
}

#[no_mangle]
pub unsafe extern "C" fn dm_result(h: *mut DmHandle, out: *mut DmResult) -> i32 {
    if h.is_null() || out.is_null() {
        return 0;
    }
    let h = &*h;
    if h.state.load(Ordering::Acquire) != STATE_DONE {
        return 0;
    }
    let guard = h.output.lock().unwrap();
    let o = match guard.as_ref() {
        Some(o) => o,
        None => return 0,
    };
    let (dirs, files, logical, disk) = *h.stats.lock().unwrap();
    *out = DmResult {
        nodes_ptr: o.nodes.as_ptr(),
        node_count: o.nodes.len() as u64,
        paths_ptr: o.paths.as_ptr(),
        paths_len: o.paths.len() as u64,
        root_index: 0,
        total_dirs: dirs,
        total_files: files,
        total_logical: logical,
        total_disk: disk,
        cluster_size: h.cluster,
        scan_ms: h.scan_ns.load(Ordering::Acquire) as f64 / 1e6,
        build_ms: h.build_ns.load(Ordering::Acquire) as f64 / 1e6,
    };
    1
}

#[no_mangle]
pub unsafe extern "C" fn dm_cancel(h: *mut DmHandle) {
    if h.is_null() {
        return;
    }
    let h = &*h;
    h.shared.cancelled.store(true, Ordering::Release);
}

#[no_mangle]
pub unsafe extern "C" fn dm_free(h: *mut DmHandle) {
    if h.is_null() {
        return;
    }
    let arc = Arc::from_raw(h);
    arc.shared.cancelled.store(true, Ordering::Release);
    drop(arc);
}
