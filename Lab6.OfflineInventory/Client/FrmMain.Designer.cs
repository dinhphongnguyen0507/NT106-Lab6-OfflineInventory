namespace Client.Form
{
    partial class FrmMain
    {
        private System.ComponentModel.IContainer components = null;

        private System.Windows.Forms.Label lblServerIp;
        private System.Windows.Forms.Label lblPort;
        private System.Windows.Forms.Label lblBranchId;
        private System.Windows.Forms.Label lblBranchName;
        private System.Windows.Forms.TextBox txtBranchId;
        private System.Windows.Forms.TextBox txtBranchName;
        private System.Windows.Forms.TextBox txtServerIp;
        private System.Windows.Forms.TextBox txtPort;
        private System.Windows.Forms.Button btnKetNoi;
        private System.Windows.Forms.Button btnDangKy;
        private System.Windows.Forms.Label lblTrangThai;
        private System.Windows.Forms.TextBox txtLog;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null)) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.lblServerIp = new System.Windows.Forms.Label();
            this.lblPort = new System.Windows.Forms.Label();
            this.lblBranchId = new System.Windows.Forms.Label();
            this.lblBranchName = new System.Windows.Forms.Label();
            this.txtBranchId = new System.Windows.Forms.TextBox();
            this.txtBranchName = new System.Windows.Forms.TextBox();
            this.txtServerIp = new System.Windows.Forms.TextBox();
            this.txtPort = new System.Windows.Forms.TextBox();
            this.btnKetNoi = new System.Windows.Forms.Button();
            this.btnDangKy = new System.Windows.Forms.Button();
            this.lblTrangThai = new System.Windows.Forms.Label();
            this.txtLog = new System.Windows.Forms.TextBox();
            this.SuspendLayout();

            // Nhãn hiển thị (AutoSize = true để không bao giờ bị cắt chữ)
            this.lblServerIp.AutoSize = true;
            this.lblServerIp.Location = new System.Drawing.Point(25, 25);
            this.lblServerIp.Text = "IP Server:";

            this.lblPort.AutoSize = true;
            this.lblPort.Location = new System.Drawing.Point(25, 60);
            this.lblPort.Text = "Port:";

            this.lblBranchId.AutoSize = true;
            this.lblBranchId.Location = new System.Drawing.Point(25, 110);
            this.lblBranchId.Text = "Mã chi nhánh:";

            this.lblBranchName.AutoSize = true;
            this.lblBranchName.Location = new System.Drawing.Point(25, 145);
            this.lblBranchName.Text = "Tên chi nhánh:";

            // Ô nhập liệu (Dịch sang X = 145 để thoáng chữ)
            this.txtServerIp.Location = new System.Drawing.Point(145, 22);
            this.txtServerIp.Size = new System.Drawing.Size(180, 23);
            this.txtServerIp.Text = "127.0.0.1";

            this.txtPort.Location = new System.Drawing.Point(145, 57);
            this.txtPort.Size = new System.Drawing.Size(180, 23);
            this.txtPort.Text = "8888";

            this.txtBranchId.Location = new System.Drawing.Point(145, 107);
            this.txtBranchId.Size = new System.Drawing.Size(180, 23);

            this.txtBranchName.Location = new System.Drawing.Point(145, 142);
            this.txtBranchName.Size = new System.Drawing.Size(180, 23);

            // Nút Kết nối
            this.btnKetNoi.Location = new System.Drawing.Point(345, 20);
            this.btnKetNoi.Size = new System.Drawing.Size(110, 60);
            this.btnKetNoi.Text = "Kết nối";
            this.btnKetNoi.Click += new System.EventHandler(this.btnKetNoi_Click);

            // Nút Đăng ký
            this.btnDangKy.Location = new System.Drawing.Point(345, 105);
            this.btnDangKy.Size = new System.Drawing.Size(110, 60);
            this.btnDangKy.Text = "Đăng ký";
            this.btnDangKy.Enabled = false;
            this.btnDangKy.Click += new System.EventHandler(this.btnDangKy_Click);

            // Nhãn trạng thái
            this.lblTrangThai.AutoSize = true;
            this.lblTrangThai.Font = new System.Drawing.Font("Segoe UI", 9.5F, System.Drawing.FontStyle.Bold);
            this.lblTrangThai.ForeColor = System.Drawing.Color.Red;
            this.lblTrangThai.Location = new System.Drawing.Point(25, 185);
            this.lblTrangThai.Text = "Trạng thái: Offline";

            // Ô Log
            this.txtLog.Location = new System.Drawing.Point(25, 215);
            this.txtLog.Multiline = true;
            this.txtLog.ReadOnly = true;
            this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtLog.Size = new System.Drawing.Size(430, 150);

            // Form chính
            this.ClientSize = new System.Drawing.Size(480, 390);
            this.Controls.Add(this.lblServerIp);
            this.Controls.Add(this.lblPort);
            this.Controls.Add(this.lblBranchId);
            this.Controls.Add(this.lblBranchName);
            this.Controls.Add(this.txtServerIp);
            this.Controls.Add(this.txtPort);
            this.Controls.Add(this.txtBranchId);
            this.Controls.Add(this.txtBranchName);
            this.Controls.Add(this.btnKetNoi);
            this.Controls.Add(this.btnDangKy);
            this.Controls.Add(this.lblTrangThai);
            this.Controls.Add(this.txtLog);
            this.Name = "FrmMain";
            this.Text = "Quản lý Kho hàng - Chi nhánh";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.FrmMain_FormClosing);
            this.ResumeLayout(false);
            this.PerformLayout();
        }
    }
}
