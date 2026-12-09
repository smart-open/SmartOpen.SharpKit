using System;
using System.Threading;
using System.Collections.Generic;
using Xunit;
using KaiWu.Toolkit.Base;

namespace KaiWu.Toolkit.Tests
{
public class ModelBaseTests
{
    private class Device : ModelBase
    {
        private string _name = "";

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }
    }

    private class Recipe : ModelBase<Guid>
    {
    }

    [Fact]
    public void ModelBase_DefaultState_IsNewWithTimestamps()
    {
        var device = new Device();

        Assert.True(device.IsNew);              // long 主键默认 0 → 新记录
        Assert.Equal(0, device.Id);
        // 两个时间戳来自两次 DateTime.Now，允许毫秒级容差
        Assert.True((device.UpdatedTime - device.CreatedTime).Duration() < TimeSpan.FromSeconds(1));
        Assert.True(DateTime.Now - device.CreatedTime < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ModelBase_SetId_NotNewAnymore()
    {
        var device = new Device { Id = 42 };
        Assert.False(device.IsNew);
        Assert.Equal(42, device.Id);
    }

    [Fact]
    public void ModelBase_IsNew_UsesTypeDefault()
    {
        var recipe = new Recipe();              // Guid 主键默认 Guid.Empty
        Assert.True(recipe.IsNew);

        recipe.Id = Guid.NewGuid();
        Assert.False(recipe.IsNew);
    }

    [Fact]
    public void ModelBase_SetProperty_RaisesNotification()
    {
        var device = new Device();
        var received = new List<string?>();
        device.PropertyChanged += (_, e) => received.Add(e.PropertyName);

        device.Id = 7;
        device.Name = "PLC-01";
        device.CreatedTime = new DateTime(2026, 1, 1);

        Assert.Equal(new string?[] { nameof(ModelBase<long>.Id), nameof(Device.Name), nameof(Device.CreatedTime) }, received);
    }

    [Fact]
    public void ModelBase_MarkUpdated_RefreshesUpdatedTime()
    {
        var device = new Device();
        var before = device.UpdatedTime;
        Thread.Sleep(35); // Windows 时钟分辨率约 15.6ms：Sleep 需 ≥2 个 tick 保证 Now 前进

        device.MarkUpdated();

        // MarkUpdated 不动 CreatedTime（允许毫秒级容差），且 UpdatedTime 有前进
        Assert.True((device.CreatedTime - before).Duration() < TimeSpan.FromSeconds(1));
        Assert.True(device.UpdatedTime > before);
    }

    [Fact]
    public void ModelBase_MarkCreated_RefreshesBothTimestamps()
    {
        var device = new Device();
        var oldCreated = device.CreatedTime;
        Thread.Sleep(35); // Windows 时钟分辨率约 15.6ms

        device.CreatedTime = new DateTime(2020, 1, 1);
        device.MarkCreated();

        Assert.NotEqual(oldCreated, device.CreatedTime);
        Assert.Equal(device.CreatedTime, device.UpdatedTime);
        Assert.True(DateTime.Now - device.CreatedTime < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ModelBase_ToString_ContainsTypeNameAndId()
    {
        var device = new Device { Id = 9 };
        Assert.Equal("Device [9]", device.ToString());
    }

    [Fact]
    public void ModelBase_GenericVersion_UsesGivenKeyType()
    {
        var recipe = new Recipe { Id = Guid.NewGuid() };
        Assert.False(recipe.IsNew);
        Assert.IsType<Guid>(recipe.Id);
    }
}
}
