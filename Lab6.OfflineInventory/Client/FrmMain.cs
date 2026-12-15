using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Client.Form
{
    public partial class FrmMain : System.Windows.Forms.Form
    {
        private readonly InventoryClient _client;

        public FrmMain()
        {
            InitializeComponent();
            _client = new InventoryClient();
        }

        private void WriteLog(string message)
        {
            if (txtLog.InvokeRequired)
            {
                txtLog.Invoke(new Action(() => WriteLog(message)));
                return;
            }
            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }

        private async void btnKetNoi_Click(object sender, EventArgs e)
        {
            string ip = txtServerIp.Text.Trim();
            if (string.IsNullOrEmpty(ip) || !int.TryParse(txtPort.Text.Trim(), out int port))
            {
                MessageBox.Show("Vui lòng nhập IP và Port hợp lệ!", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnKetNoi.Enabled = false;
                WriteLog($"Đang kết nối tới Server {ip}:{port}...");

                bool isConnected = await _client.ConnectAsync(ip, port);

                if (isConnected)
                {
                    lblTrangThai.Text = "Trạng thái: Online";
                    lblTrangThai.ForeColor = Color.Green;
                    btnDangKy.Enabled = true;
                    WriteLog("Kết nối Server thành công!");
                }
                else
                {
                    lblTrangThai.Text = "Trạng thái: Offline";
                    lblTrangThai.ForeColor = Color.Red;
                    btnKetNoi.Enabled = true;
                    WriteLog("Kết nối thất bại. Vui lòng kiểm tra lại Server!");
                }
            }
            catch (Exception ex)
            {
                lblTrangThai.Text = "Trạng thái: Offline";
                lblTrangThai.ForeColor = Color.Red;
                btnKetNoi.Enabled = true;
                WriteLog($"Lỗi kết nối: {ex.Message}");
            }
        }

        private async void btnDangKy_Click(object sender, EventArgs e)
        {
            string branchId = txtBranchId.Text.Trim();
            string branchName = txtBranchName.Text.Trim();

            if (string.IsNullOrEmpty(branchId) || string.IsNullOrEmpty(branchName))
            {
                MessageBox.Show("Vui lòng nhập đầy đủ Mã chi nhánh và Tên chi nhánh!", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                btnDangKy.Enabled = false;
                WriteLog($"Đang gửi đăng ký chi nhánh [{branchId} - {branchName}]...");

                var response = await _client.RegisterBranchAsync(branchId, branchName);

                if (response != null && response.Success)
                {
                    WriteLog($"Đăng ký thành công: {response.Message}");
                    MessageBox.Show("Đăng ký chi nhánh thành công!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    txtBranchId.ReadOnly = true;
                    txtBranchName.ReadOnly = true;
                }
                else
                {
                    string err = response?.Message ?? "Không nhận được phản hồi hợp lệ từ Server.";
                    WriteLog($"Đăng ký thất bại: {err}");
                    MessageBox.Show($"Lỗi đăng ký: {err}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    btnDangKy.Enabled = true;
                }
            }
            catch (Exception ex)
            {
                WriteLog($"Lỗi ngoại lệ khi đăng ký: {ex.Message}");
                btnDangKy.Enabled = true;
            }
        }

        private void FrmMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                _client?.Disconnect();
            }
            catch
            {
            }
        }
    }

    public class RegisterBranchResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class InventoryClient
    {
        public async Task<bool> ConnectAsync(string ip, int port)
        {
            await Task.Delay(500);
            return true;
        }

        public async Task<RegisterBranchResponse> RegisterBranchAsync(string branchId, string branchName)
        {
            await Task.Delay(500);
            return new RegisterBranchResponse
            {
                Success = true,
                Message = $"Đã lưu chi nhánh {branchId} ({branchName})"
            };
        }

        public void Disconnect() { }
    }
}
