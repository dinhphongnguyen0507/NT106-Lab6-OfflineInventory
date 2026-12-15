namespace Client.Form
{
    partial class FrmMain
    {
        private System.ComponentModel.IContainer components = null;

        private GroupBox grpConnection;
        private Label lblServerIp;
        private TextBox txtServerIp;
        private Label lblPort;
        private TextBox txtPort;
        private Label lblBranchId;
        private TextBox txtBranchId;
        private Label lblBranchName;
        private TextBox txtBranchName;
        private Button btnKetNoi;
        private Button btnSyncNow;
        private Button btnToggleOffline;

        private Panel pnlStatus;
        private Label lblTrangThai;
        private Label lblOutboxStats;

        private TabControl tabMain;
        private TabPage tabInventory;
        private TabPage tabOutbox;
        private TabPage tabConflicts;

        private DataGridView dgvProducts;
        private GroupBox grpActions;
        private Label lblSelectedSku;
        private Label lblQty;
        private NumericUpDown numQuantity;
        private Button btnImport;
        private Button btnExport;
        private Button btnBatch5;
        private Button btnBatch20;
        private Label lblNewName;
        private TextBox txtNewName;
        private Button btnRename;

        private DataGridView dgvOutbox;
        private DataGridView dgvConflicts;
        private Button btnResolveConflict;

        private TextBox txtLog;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null)) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            grpConnection = new GroupBox();
            lblServerIp = new Label();
            txtServerIp = new TextBox();
            lblPort = new Label();
            txtPort = new TextBox();
            lblBranchId = new Label();
            txtBranchId = new TextBox();
            lblBranchName = new Label();
            txtBranchName = new TextBox();
            btnKetNoi = new Button();
            btnSyncNow = new Button();
            btnToggleOffline = new Button();

            pnlStatus = new Panel();
            lblTrangThai = new Label();
            lblOutboxStats = new Label();

            tabMain = new TabControl();
            tabInventory = new TabPage();
            tabOutbox = new TabPage();
            tabConflicts = new TabPage();

            dgvProducts = new DataGridView();
            grpActions = new GroupBox();
            lblSelectedSku = new Label();
            lblQty = new Label();
            numQuantity = new NumericUpDown();
            btnImport = new Button();
            btnExport = new Button();
            btnBatch5 = new Button();
            btnBatch20 = new Button();
            lblNewName = new Label();
            txtNewName = new TextBox();
            btnRename = new Button();

            dgvOutbox = new DataGridView();
            dgvConflicts = new DataGridView();
            btnResolveConflict = new Button();
            txtLog = new TextBox();

            grpConnection.SuspendLayout();
            pnlStatus.SuspendLayout();
            tabMain.SuspendLayout();
            tabInventory.SuspendLayout();
            tabOutbox.SuspendLayout();
            tabConflicts.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)dgvProducts).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numQuantity).BeginInit();
            ((System.ComponentModel.ISupportInitialize)dgvOutbox).BeginInit();
            ((System.ComponentModel.ISupportInitialize)dgvConflicts).BeginInit();
            grpActions.SuspendLayout();
            SuspendLayout();

            // grpConnection
            grpConnection.Location = new Point(12, 8);
            grpConnection.Name = "grpConnection";
            grpConnection.Size = new Size(960, 74);
            grpConnection.TabIndex = 0;
            grpConnection.TabStop = false;
            grpConnection.Text = "Kết nối & Chi nhánh";

            lblServerIp.AutoSize = true;
            lblServerIp.Location = new Point(12, 30);
            lblServerIp.Text = "IP Server:";

            txtServerIp.Location = new Point(78, 27);
            txtServerIp.Size = new Size(125, 27);
            txtServerIp.Text = "127.0.0.1";

            lblPort.AutoSize = true;
            lblPort.Location = new Point(212, 30);
            lblPort.Text = "Port:";

            txtPort.Location = new Point(250, 27);
            txtPort.Size = new Size(62, 27);
            txtPort.Text = "5000";

            lblBranchId.AutoSize = true;
            lblBranchId.Location = new Point(322, 30);
            lblBranchId.Text = "Mã CN:";

            txtBranchId.Location = new Point(375, 27);
            txtBranchId.Size = new Size(95, 27);
            txtBranchId.Text = "CN-A";

            lblBranchName.AutoSize = true;
            lblBranchName.Location = new Point(478, 30);
            lblBranchName.Text = "Tên CN:";

            txtBranchName.Location = new Point(534, 27);
            txtBranchName.Size = new Size(140, 27);
            txtBranchName.Text = "Chi nhánh A";

            btnKetNoi.Location = new Point(682, 22);
            btnKetNoi.Size = new Size(108, 36);
            btnKetNoi.BackColor = Color.SteelBlue;
            btnKetNoi.ForeColor = Color.White;
            btnKetNoi.FlatStyle = FlatStyle.Flat;
            btnKetNoi.Text = "Kết nối & Sync";
            btnKetNoi.Click += btnKetNoi_Click;

            btnSyncNow.Location = new Point(796, 22);
            btnSyncNow.Size = new Size(74, 36);
            btnSyncNow.Text = "Đồng bộ";
            btnSyncNow.Click += btnSyncNow_Click;

            btnToggleOffline.Location = new Point(876, 22);
            btnToggleOffline.Size = new Size(74, 36);
            btnToggleOffline.Text = "Ngắt thử";
            btnToggleOffline.Click += btnToggleOffline_Click;

            grpConnection.Controls.AddRange([
                lblServerIp, txtServerIp, lblPort, txtPort,
                lblBranchId, txtBranchId, lblBranchName, txtBranchName,
                btnKetNoi, btnSyncNow, btnToggleOffline
            ]);

            // pnlStatus
            pnlStatus.BorderStyle = BorderStyle.FixedSingle;
            pnlStatus.Location = new Point(12, 88);
            pnlStatus.Size = new Size(960, 38);

            lblTrangThai.AutoSize = true;
            lblTrangThai.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
            lblTrangThai.ForeColor = Color.DarkRed;
            lblTrangThai.Location = new Point(12, 8);
            lblTrangThai.Text = "● NGOẠI TUYẾN (OFFLINE)";

            lblOutboxStats.AutoSize = true;
            lblOutboxStats.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            lblOutboxStats.Location = new Point(280, 9);
            lblOutboxStats.Text = "Hàng chờ (Outbox): 0 | Đã đồng bộ: 0 | Xung đột chờ: 0";

            pnlStatus.Controls.AddRange([lblTrangThai, lblOutboxStats]);

            // tabMain
            tabMain.Location = new Point(12, 134);
            tabMain.Size = new Size(960, 380);
            tabMain.Controls.AddRange([tabInventory, tabOutbox, tabConflicts]);

            // tabInventory
            tabInventory.Text = "Kho hàng & Thao tác";
            tabInventory.Padding = new Padding(6);

            dgvProducts.AllowUserToAddRows = false;
            dgvProducts.AllowUserToDeleteRows = false;
            dgvProducts.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            dgvProducts.Location = new Point(6, 6);
            dgvProducts.MultiSelect = false;
            dgvProducts.ReadOnly = true;
            dgvProducts.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvProducts.Size = new Size(938, 222);
            dgvProducts.SelectionChanged += dgvProducts_SelectionChanged;

            grpActions.Location = new Point(6, 234);
            grpActions.Size = new Size(938, 112);
            grpActions.Text = "Thao tác tồn kho (hoạt động cả Online và Offline)";

            lblSelectedSku.AutoSize = true;
            lblSelectedSku.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            lblSelectedSku.Location = new Point(12, 26);
            lblSelectedSku.Text = "SKU đang chọn: (chưa có)";

            lblQty.AutoSize = true;
            lblQty.Location = new Point(220, 27);
            lblQty.Text = "Số lượng:";

            numQuantity.Location = new Point(288, 24);
            numQuantity.Maximum = 100000;
            numQuantity.Minimum = 1;
            numQuantity.Size = new Size(76, 27);
            numQuantity.Value = 1;

            btnImport.Location = new Point(374, 21);
            btnImport.Size = new Size(105, 32);
            btnImport.BackColor = Color.SeaGreen;
            btnImport.ForeColor = Color.White;
            btnImport.FlatStyle = FlatStyle.Flat;
            btnImport.Text = "Nhập kho (+)";
            btnImport.Click += btnImport_Click;

            btnExport.Location = new Point(485, 21);
            btnExport.Size = new Size(115, 32);
            btnExport.BackColor = Color.IndianRed;
            btnExport.ForeColor = Color.White;
            btnExport.FlatStyle = FlatStyle.Flat;
            btnExport.Text = "Bán / Xuất (-)";
            btnExport.Click += btnExport_Click;

            btnBatch5.Location = new Point(612, 21);
            btnBatch5.Size = new Size(150, 32);
            btnBatch5.Text = "Tạo 5 phiếu xuất (D7)";
            btnBatch5.Click += btnBatch5_Click;

            btnBatch20.Location = new Point(768, 21);
            btnBatch20.Size = new Size(156, 32);
            btnBatch20.Text = "Tạo 20 phiếu xuất (D5)";
            btnBatch20.Click += btnBatch20_Click;

            lblNewName.AutoSize = true;
            lblNewName.Location = new Point(12, 69);
            lblNewName.Text = "Tên mới cho SKU:";

            txtNewName.Location = new Point(132, 66);
            txtNewName.Size = new Size(347, 27);

            btnRename.Location = new Point(485, 63);
            btnRename.Size = new Size(155, 32);
            btnRename.Text = "Đổi tên mặt hàng (D4)";
            btnRename.Click += btnRename_Click;

            grpActions.Controls.AddRange([
                lblSelectedSku, lblQty, numQuantity,
                btnImport, btnExport, btnBatch5, btnBatch20,
                lblNewName, txtNewName, btnRename
            ]);
            tabInventory.Controls.AddRange([dgvProducts, grpActions]);

            // tabOutbox
            tabOutbox.Text = "Hàng chờ (Outbox)";
            tabOutbox.Padding = new Padding(6);
            dgvOutbox.AllowUserToAddRows = false;
            dgvOutbox.AllowUserToDeleteRows = false;
            dgvOutbox.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            dgvOutbox.Dock = DockStyle.Fill;
            dgvOutbox.ReadOnly = true;
            dgvOutbox.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            tabOutbox.Controls.Add(dgvOutbox);

            // tabConflicts
            tabConflicts.Text = "Xung đột (Conflict Log)";
            tabConflicts.Padding = new Padding(6);
            dgvConflicts.AllowUserToAddRows = false;
            dgvConflicts.AllowUserToDeleteRows = false;
            dgvConflicts.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            dgvConflicts.Location = new Point(6, 6);
            dgvConflicts.MultiSelect = false;
            dgvConflicts.ReadOnly = true;
            dgvConflicts.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvConflicts.Size = new Size(938, 298);

            btnResolveConflict.Location = new Point(6, 310);
            btnResolveConflict.Size = new Size(220, 34);
            btnResolveConflict.BackColor = Color.DarkOrange;
            btnResolveConflict.ForeColor = Color.White;
            btnResolveConflict.FlatStyle = FlatStyle.Flat;
            btnResolveConflict.Text = "Xử lý xung đột đang chọn...";
            btnResolveConflict.Click += btnResolveConflict_Click;

            tabConflicts.Controls.AddRange([dgvConflicts, btnResolveConflict]);

            // txtLog
            txtLog.Location = new Point(12, 522);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Size = new Size(960, 128);

            // FrmMain
            ClientSize = new Size(984, 662);
            MinimumSize = new Size(984, 662);
            Controls.AddRange([grpConnection, pnlStatus, tabMain, txtLog]);
            Name = "FrmMain";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Quản lý Kho hàng Ngoại tuyến - Chi nhánh";
            FormClosing += FrmMain_FormClosing;
            Load += FrmMain_Load;

            grpConnection.ResumeLayout(false);
            grpConnection.PerformLayout();
            pnlStatus.ResumeLayout(false);
            pnlStatus.PerformLayout();
            tabMain.ResumeLayout(false);
            tabInventory.ResumeLayout(false);
            tabOutbox.ResumeLayout(false);
            tabConflicts.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)dgvProducts).EndInit();
            ((System.ComponentModel.ISupportInitialize)numQuantity).EndInit();
            ((System.ComponentModel.ISupportInitialize)dgvOutbox).EndInit();
            ((System.ComponentModel.ISupportInitialize)dgvConflicts).EndInit();
            grpActions.ResumeLayout(false);
            grpActions.PerformLayout();
            ResumeLayout(false);
            PerformLayout();
        }
    }
}
