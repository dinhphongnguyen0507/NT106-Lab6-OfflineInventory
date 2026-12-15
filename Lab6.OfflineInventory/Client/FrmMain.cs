using Client.Data;
using Client.Services;
using Lab6.Shared.DTOs;

namespace Client.Form
{
    public partial class FrmMain : System.Windows.Forms.Form
    {
        private readonly string _dataDirectory;
        private readonly SyncManager _syncManager;
        private bool _manualOfflineMode;
        private bool _showingConflictDialog;

        public FrmMain()
            : this(null)
        {
        }

        public FrmMain(string? dataDirectory)
        {
            InitializeComponent();
            _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
                ? LocalDatabase.GetDefaultDataDirectory()
                : dataDirectory;

            _syncManager = new SyncManager(_dataDirectory);
            _syncManager.OnlineStatusChanged += OnOnlineStatusChanged;
            _syncManager.DataChanged += OnDataChanged;
            _syncManager.ConflictDetected += OnConflictDetected;
            _syncManager.LogMessage += WriteLog;
        }

        private async void FrmMain_Load(object sender, EventArgs e)
        {
            ClientSessionConfig? saved = LocalDatabase.LoadSessionConfig(_dataDirectory);
            if (saved is not null && !string.IsNullOrWhiteSpace(saved.BranchId))
            {
                txtServerIp.Text = saved.ServerIp;
                txtPort.Text = saved.ServerPort.ToString();
                txtBranchId.Text = saved.BranchId;
                txtBranchName.Text = saved.BranchName;
                Text = $"Kho hàng Ngoại tuyến - {saved.BranchId} ({saved.BranchName})";

                WriteLog($"Phục hồi phiên chi nhánh '{saved.BranchId}' từ đĩa ({_dataDirectory}).");

                try
                {
                    await _syncManager.StartAsync(saved.ServerIp, saved.ServerPort, saved.BranchId, saved.BranchName);
                    txtBranchId.ReadOnly = true;
                }
                catch (Exception ex)
                {
                    WriteLog($"Lỗi khởi động lại phiên: {ex.Message}");
                }
            }
            else
            {
                WriteLog($"Thư mục dữ liệu cục bộ: {_dataDirectory}");
                UpdateStatusBar(false);
            }
        }

        private async void btnKetNoi_Click(object sender, EventArgs e)
        {
            string ip = txtServerIp.Text.Trim();
            string branchId = txtBranchId.Text.Trim();
            string branchName = txtBranchName.Text.Trim();

            if (string.IsNullOrWhiteSpace(ip) || !int.TryParse(txtPort.Text.Trim(), out int port) || port is < 1 or > 65535)
            {
                MessageBox.Show("Vui lòng nhập IP và Port hợp lệ!", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(branchId) || string.IsNullOrWhiteSpace(branchName))
            {
                MessageBox.Show("Vui lòng nhập Mã chi nhánh và Tên chi nhánh!", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnKetNoi.Enabled = false;
                _manualOfflineMode = false;
                btnToggleOffline.Text = "Ngắt thử";
                Text = $"Kho hàng Ngoại tuyến - {branchId} ({branchName})";

                await _syncManager.StartAsync(ip, port, branchId, branchName);
                txtBranchId.ReadOnly = true;
            }
            catch (Exception ex)
            {
                WriteLog($"Lỗi kết nối: {ex.Message}");
                MessageBox.Show($"Lỗi kết nối: {ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnKetNoi.Enabled = true;
            }
        }

        private async void btnSyncNow_Click(object sender, EventArgs e)
        {
            if (_syncManager.LocalDb is null)
            {
                MessageBox.Show("Vui lòng kết nối / đăng nhập chi nhánh trước.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                btnSyncNow.Enabled = false;
                _manualOfflineMode = false;
                btnToggleOffline.Text = "Ngắt thử";
                await _syncManager.ManualSyncAsync();
            }
            catch (Exception ex)
            {
                WriteLog($"Lỗi đồng bộ: {ex.Message}");
            }
            finally
            {
                btnSyncNow.Enabled = true;
            }
        }

        private async void btnToggleOffline_Click(object sender, EventArgs e)
        {
            if (_syncManager.LocalDb is null)
            {
                MessageBox.Show("Vui lòng khởi tạo chi nhánh trước.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!_manualOfflineMode)
            {
                _manualOfflineMode = true;
                btnToggleOffline.Text = "Nối lại";
                _syncManager.GoOffline();
            }
            else
            {
                _manualOfflineMode = false;
                btnToggleOffline.Text = "Ngắt thử";
                await _syncManager.GoOnlineAsync();
            }
        }

        private async void btnImport_Click(object sender, EventArgs e)
        {
            string? sku = GetSelectedSku();
            if (sku is null)
            {
                return;
            }

            try
            {
                await _syncManager.ImportStockAsync(sku, (int)numQuantity.Value);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Lỗi nhập kho", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void btnExport_Click(object sender, EventArgs e)
        {
            string? sku = GetSelectedSku();
            if (sku is null)
            {
                return;
            }

            try
            {
                await _syncManager.ExportStockAsync(sku, (int)numQuantity.Value);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Lỗi xuất kho", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void btnBatch5_Click(object sender, EventArgs e)
        {
            string? sku = GetSelectedSku();
            if (sku is null)
            {
                return;
            }

            await _syncManager.CreateMultipleExportsAsync(sku, 5, 1);
        }

        private async void btnBatch20_Click(object sender, EventArgs e)
        {
            string? sku = GetSelectedSku();
            if (sku is null)
            {
                return;
            }

            await _syncManager.CreateMultipleExportsAsync(sku, 20, 1);
        }

        private async void btnRename_Click(object sender, EventArgs e)
        {
            string? sku = GetSelectedSku();
            if (sku is null)
            {
                return;
            }

            string newName = txtNewName.Text.Trim();
            if (string.IsNullOrWhiteSpace(newName))
            {
                MessageBox.Show("Vui lòng nhập tên mới cho mặt hàng.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                await _syncManager.RenameProductAsync(sku, newName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Lỗi đổi tên", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void btnResolveConflict_Click(object sender, EventArgs e)
        {
            if (dgvConflicts.CurrentRow?.DataBoundItem is not ConflictDto conflict)
            {
                MessageBox.Show("Vui lòng chọn một dòng xung đột.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!string.Equals(conflict.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Xung đột này đã được xử lý trước đó.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            await ShowConflictPromptAsync(conflict);
        }

        private void dgvProducts_SelectionChanged(object sender, EventArgs e)
        {
            if (dgvProducts.CurrentRow?.DataBoundItem is LocalProductView item)
            {
                lblSelectedSku.Text = $"SKU đang chọn: {item.Sku} ({item.EffectiveName})";
                if (string.IsNullOrWhiteSpace(txtNewName.Text))
                {
                    txtNewName.Text = item.EffectiveName;
                }
            }
        }

        private string? GetSelectedSku()
        {
            if (_syncManager.LocalDb is null)
            {
                MessageBox.Show("Vui lòng bấm 'Kết nối & Sync' để chọn chi nhánh trước.", "Chưa đăng nhập chi nhánh", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }

            if (dgvProducts.CurrentRow?.DataBoundItem is LocalProductView item)
            {
                return item.Sku;
            }

            MessageBox.Show("Vui lòng chọn một mặt hàng trong bảng kho.", "Chưa chọn SKU", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        private void OnOnlineStatusChanged(bool isOnline)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(() => UpdateStatusBar(isOnline));
                return;
            }
            UpdateStatusBar(isOnline);
        }

        private void OnDataChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(RefreshAllGrids);
                return;
            }
            RefreshAllGrids();
        }

        private void OnConflictDetected(ConflictDto conflict)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(async () => await ShowConflictPromptAsync(conflict));
                return;
            }
            _ = ShowConflictPromptAsync(conflict);
        }

        private async Task ShowConflictPromptAsync(ConflictDto conflict)
        {
            if (_showingConflictDialog)
            {
                return;
            }

            _showingConflictDialog = true;
            try
            {
                using var dialog = new FrmConflictResolution(conflict);
                if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedChoice is not null)
                {
                    ConflictResolveResponse resp = await _syncManager.ResolveConflictAsync(conflict.ConflictId, dialog.SelectedChoice);
                    if (!resp.Success)
                    {
                        MessageBox.Show(resp.Message, "Lỗi xử lý xung đột", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Lỗi xử lý xung đột", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _showingConflictDialog = false;
            }
        }

        private void UpdateStatusBar(bool isOnline)
        {
            if (isOnline)
            {
                lblTrangThai.Text = "● TRỰC TUYẾN (ONLINE)";
                lblTrangThai.ForeColor = Color.ForestGreen;
            }
            else
            {
                lblTrangThai.Text = "● NGOẠI TUYẾN (OFFLINE)";
                lblTrangThai.ForeColor = Color.DarkRed;
            }

            RefreshOutboxStatsLabel();
        }

        private void RefreshOutboxStatsLabel()
        {
            LocalDatabase? db = _syncManager.LocalDb;
            if (db is null)
            {
                lblOutboxStats.Text = "Hàng chờ (Outbox): 0 | Đã đồng bộ: 0 | Xung đột chờ: 0";
                return;
            }

            (int pending, int synced, int conflict, _) = db.GetOutboxCounts();
            int pendingConflicts = db.GetPendingConflicts().Count;
            int branchTxCount = db.GetBranchSyncedTransactionCount(_syncManager.BranchId);

            lblOutboxStats.Text =
                $"Hàng chờ (Outbox): {pending} | Đã gửi: {synced} | Phiếu CN trên Server: {branchTxCount} | Xung đột chờ: {Math.Max(conflict, pendingConflicts)}";
        }

        private void RefreshAllGrids()
        {
            LocalDatabase? db = _syncManager.LocalDb;
            if (db is null)
            {
                return;
            }

            string? selectedSku = (dgvProducts.CurrentRow?.DataBoundItem as LocalProductView)?.Sku;

            List<LocalProductView> products = db.GetEffectiveProducts();
            dgvProducts.DataSource = null;
            dgvProducts.DataSource = products;

            if (dgvProducts.Columns[nameof(LocalProductView.UpdatedAtUtc)] is { } updatedAtCol)
            {
                updatedAtCol.DefaultCellStyle.Format = "HH:mm:ss";
            }

            if (selectedSku is not null)
            {
                foreach (DataGridViewRow row in dgvProducts.Rows)
                {
                    if (row.DataBoundItem is LocalProductView p &&
                        string.Equals(p.Sku, selectedSku, StringComparison.OrdinalIgnoreCase))
                    {
                        row.Selected = true;
                        dgvProducts.CurrentCell = row.Cells[0];
                        break;
                    }
                }
            }

            dgvOutbox.DataSource = null;
            dgvOutbox.DataSource = db.GetAllOutboxOperations();

            dgvConflicts.DataSource = null;
            dgvConflicts.DataSource = db.GetAllConflicts();

            RefreshOutboxStatsLabel();
        }

        private void WriteLog(string message)
        {
            if (IsDisposed) return;
            if (txtLog.InvokeRequired)
            {
                txtLog.BeginInvoke(() => WriteLog(message));
                return;
            }

            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }

        private void FrmMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            _syncManager.OnlineStatusChanged -= OnOnlineStatusChanged;
            _syncManager.DataChanged -= OnDataChanged;
            _syncManager.ConflictDetected -= OnConflictDetected;
            _syncManager.LogMessage -= WriteLog;
            _syncManager.Dispose();
        }
    }
}
